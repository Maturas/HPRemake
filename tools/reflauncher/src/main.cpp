// reflauncher - boots the original HP1 engine DLLs (Core/Engine/Window/WinDrv/...) without HP.exe, for use as a
// local reference (screenshots, instrumented recordings). LOCAL RESEARCH TOOL ONLY: never part of any build or
// distribution of the remake; it loads the player's own installed DLLs and packages and writes only to work\ref\.
// See README.md for usage.
//
// Boot sequence = stock UE1 launcher sequence (cross-checked against the shape of appInit in Core.dll!0x54980):
//   appInit -> InitWindowing -> StaticLoadClass("ini:Engine.Engine.GameEngine") -> StaticConstructObject ->
//   UGameEngine::Init -> main loop (Tick, window-manager tick, max-tick-rate sleep, Win32 message pump) ->
//   appPreExit -> appExit.
#include "platform.h"
#include <cstdio>
#include <cmath>
#include <map>
#include <wincodec.h>
#include <shellapi.h>
#include <mmsystem.h>
#include <intrin.h>

// The original launcher exports GPackage; every engine DLL also exports its own. Core reads only its own copy
// (appInit takes the package name as a parameter), but we export it for parity with HP.exe.
extern "C" __declspec(dllexport) TCHAR GPackage[64] = L"HP";

// ---------------------------------------------------------------------------------------------------------
// Options
// ---------------------------------------------------------------------------------------------------------
struct FOptions {
	bool Sound = false; // owner rule 2026-11-13: -nosound is added unless -sound
	std::wstring Map, Renderer, InputFile, TraceClass, TraceProps = L"Location,Velocity,Acceleration,Rotation,Physics,AnimSequence,AnimFrame,Base",
		TraceOut, ShotName, HP1Dir, OutDir;
	int ResX = 0, ResY = 0, Bits = 0, ExitAfter = 0, Seed = -1, TraceFrom = 0;
	double FixedDT = 0, MaxFps = 0;
	bool Windowed = false, Fresh = false, MsgBox = false, GdiShot = false, RealInput = false;
	std::vector<int> ShotFrames;
	bool HaveCam = false; float Cam[6] = {};
	int CamFrame = 0;
	std::vector<std::wstring> Sets;   // -set=Section:Key=Value
	std::vector<std::wstring> TraceExtra;   // -traceextra=Class:Prop,Prop,... (first actor that IsA Class; columns Class.Prop)
	// Lighting reference (M1)
	int LmDumpFrame = 0; std::wstring LmSurfs, LmDumpName;
	struct FView { int Frame; std::wstring Name; float V[6]; };
	std::vector<FView> Views;   // -view=... -viewframe= -viewshot= (one) or -views=<file> (many)
	float View[6] = {}; int ViewFrame = 0; std::wstring ViewShotName, ViewsFile;
	bool HaveView = false, WhiteTex = false, NoActors = false, ScreenCopy = false, NoDynLights = false;
	std::wstring Passthrough;
	std::wstring IsolateRand = L"Fire,Render";   // -isolaterand=Fire,Render | none
	std::wstring IsolateRandCallers = L"Engine+0xbf640-0xc6db0"; bool RandLog = false;   // UParticle/AParticleFX code
	// M3: -traceisa (trace every live level actor that IsA one of the comma-separated -trace classes, re-collected every
	// tick), -watch=Class[+Class]:Path,Path,... (change log), -eventsout=file.csv (spawn/destroy/sound/watch events).
	bool TraceIsA = false;
	std::vector<std::wstring> Watch;
	std::wstring EventsOut;
	int EventsFrom = -1;   // -eventsfrom=N (default: -tracefrom)
	// M4.0: -tracechanged (with -traceisa: an actor's row is written when it is first seen and then only on ticks where
	// one of its columns changed - map smoke traces of every actor stay small), -traceexclude=Class,... (IsA classes
	// left out of the trace, e.g. ParticleFX whose lifetime depends on rendering).
	bool TraceChanged = false;
	std::wstring TraceExclude;
	int ExitAfterLevel = -1;   // -exitafterlevel=N: request exit N ticks after the first level change (event `level`)
} Opt;

static bool ParseOpt(const std::wstring& a, const wchar_t* Name, std::wstring& Out) {
	size_t n = wcslen(Name);
	if (a.size() > n && !_wcsnicmp(a.c_str(), Name, n)) { Out = a.substr(n); return true; }
	return false;
}
static double ParseNumberOrFraction(const std::wstring& s) {
	size_t p = s.find(L'/');
	if (p != std::wstring::npos) return _wtof(s.substr(0, p).c_str()) / _wtof(s.substr(p + 1).c_str());
	return _wtof(s.c_str());
}
static std::vector<std::wstring> SplitArgs(const wchar_t* Cmd) {
	int n = 0;
	LPWSTR* v = CommandLineToArgvW(Cmd, &n);
	std::vector<std::wstring> r;
	for (int i = 1; i < n; i++) r.push_back(v[i]);
	LocalFree(v);
	return r;
}
static void ParseOptions() {
	for (auto& a : SplitArgs(GetCommandLineW())) {
		std::wstring v;
		if (ParseOpt(a, L"-map=", v)) Opt.Map = v;
		else if (ParseOpt(a, L"-res=", v)) swscanf(v.c_str(), L"%dx%d", &Opt.ResX, &Opt.ResY);
		else if (ParseOpt(a, L"-bits=", v)) Opt.Bits = _wtoi(v.c_str());
		else if (!_wcsicmp(a.c_str(), L"-windowed")) Opt.Windowed = true;
		else if (!_wcsicmp(a.c_str(), L"-sound")) Opt.Sound = true; // owner rule 2026-11-13: test runs are silent unless -sound
		else if (ParseOpt(a, L"-renderer=", v)) Opt.Renderer = v;
		else if (ParseOpt(a, L"-fixeddt=", v)) Opt.FixedDT = ParseNumberOrFraction(v);
		else if (ParseOpt(a, L"-maxfps=", v)) Opt.MaxFps = _wtof(v.c_str());
		else if (ParseOpt(a, L"-exitafter=", v)) Opt.ExitAfter = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-shot=", v)) { for (wchar_t* t = wcstok(&v[0], L","); t; t = wcstok(nullptr, L",")) Opt.ShotFrames.push_back(_wtoi(t)); }
		else if (ParseOpt(a, L"-shotname=", v)) Opt.ShotName = v;
		else if (ParseOpt(a, L"-cam=", v)) { Opt.HaveCam = swscanf(v.c_str(), L"%f,%f,%f,%f,%f,%f", &Opt.Cam[0], &Opt.Cam[1], &Opt.Cam[2], &Opt.Cam[3], &Opt.Cam[4], &Opt.Cam[5]) == 6; }
		else if (ParseOpt(a, L"-camframe=", v)) Opt.CamFrame = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-trace=", v)) Opt.TraceClass = v;
		else if (ParseOpt(a, L"-traceprops=", v)) Opt.TraceProps = v;
		else if (ParseOpt(a, L"-traceout=", v)) Opt.TraceOut = v;
		else if (ParseOpt(a, L"-tracefrom=", v)) Opt.TraceFrom = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-traceextra=", v)) Opt.TraceExtra.push_back(v);
		else if (ParseOpt(a, L"-input=", v)) Opt.InputFile = v;
		else if (ParseOpt(a, L"-seed=", v)) Opt.Seed = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-hp1dir=", v)) Opt.HP1Dir = v;
		else if (ParseOpt(a, L"-outdir=", v)) Opt.OutDir = v;
		else if (ParseOpt(a, L"-set=", v)) Opt.Sets.push_back(v);
		else if (ParseOpt(a, L"-lmdump=", v)) Opt.LmDumpFrame = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-lmsurfs=", v)) Opt.LmSurfs = v;
		else if (ParseOpt(a, L"-lmdumpname=", v)) Opt.LmDumpName = v;
		else if (ParseOpt(a, L"-view=", v)) { Opt.HaveView = swscanf(v.c_str(), L"%f,%f,%f,%f,%f,%f", &Opt.View[0], &Opt.View[1], &Opt.View[2], &Opt.View[3], &Opt.View[4], &Opt.View[5]) == 6; }
		else if (ParseOpt(a, L"-viewframe=", v)) Opt.ViewFrame = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-viewshot=", v)) Opt.ViewShotName = v;
		else if (ParseOpt(a, L"-views=", v)) Opt.ViewsFile = v;
		else if (!_wcsicmp(a.c_str(), L"-whitetex")) Opt.WhiteTex = true;
		else if (!_wcsicmp(a.c_str(), L"-noactors")) Opt.NoActors = true;
		else if (!_wcsicmp(a.c_str(), L"-screencopy")) Opt.ScreenCopy = true;
		else if (!_wcsicmp(a.c_str(), L"-nodynlights")) Opt.NoDynLights = true;
		else if (!_wcsicmp(a.c_str(), L"-fresh")) Opt.Fresh = true;
		else if (!_wcsicmp(a.c_str(), L"-gdishot")) Opt.GdiShot = true;
		else if (!_wcsicmp(a.c_str(), L"-msgbox")) Opt.MsgBox = true;
		else if (!_wcsicmp(a.c_str(), L"-realinput")) Opt.RealInput = true;
		else if (ParseOpt(a, L"-isolaterand=", v)) Opt.IsolateRand = v;
		else if (ParseOpt(a, L"-isolaterandcaller=", v)) Opt.IsolateRandCallers = v;
		else if (!_wcsicmp(a.c_str(), L"-randlog")) Opt.RandLog = true;
		else if (!_wcsicmp(a.c_str(), L"-traceisa")) Opt.TraceIsA = true;
		else if (!_wcsicmp(a.c_str(), L"-tracechanged")) Opt.TraceChanged = true;
		else if (ParseOpt(a, L"-traceexclude=", v)) Opt.TraceExclude = v;
		else if (ParseOpt(a, L"-exitafterlevel=", v)) Opt.ExitAfterLevel = _wtoi(v.c_str());
		else if (ParseOpt(a, L"-watch=", v)) Opt.Watch.push_back(v);
		else if (ParseOpt(a, L"-eventsout=", v)) Opt.EventsOut = v;
		else if (ParseOpt(a, L"-eventsfrom=", v)) Opt.EventsFrom = _wtoi(v.c_str());
		else if (wcsstr(_wcslwr(&std::wstring(a)[0]), L"fullscreen")) { /* owner rule: never fullscreen - dropped */ }
		else { Opt.Passthrough += L" "; Opt.Passthrough += (a.find(L' ') != std::wstring::npos ? L"\"" + a + L"\"" : a); }
	}
}
static std::wstring WithSlash(std::wstring p) { if (!p.empty() && p.back() != L'\\' && p.back() != L'/') p += L'\\'; return p; }
static std::wstring FullPath(const std::wstring& p) { wchar_t b[2048]; GetFullPathNameW(p.c_str(), 2048, b, nullptr); return b; }

// ---------------------------------------------------------------------------------------------------------
// Engine entry points that are virtual members (called directly by their exported mangled names, thiscall).
// The engine object's class is Engine.GameEngine ([Engine.Engine] GameEngine= in Default.ini), so calling
// UGameEngine's implementations directly is what the virtual dispatch would do.
// ---------------------------------------------------------------------------------------------------------
typedef void(__thiscall* FnVoid)(void*);
typedef void(__thiscall* FnTick)(void*, FLOAT);
typedef FLOAT(__thiscall* FnFloat)(void*);
typedef UBOOL(__thiscall* FnExec)(void*, const TCHAR*, FOutputDevice&);
typedef UBOOL(__thiscall* FnCauseInput)(void*, INT, INT, FLOAT);
typedef UBOOL(__thiscall* FnExportText)(void*, INT, TCHAR*, BYTE*, BYTE*, INT);
struct FEngineApi {
	FnVoid Init; FnTick Tick; FnFloat GetMaxTickRate; FnExec EngineExec; void** EngineExecVtbl;
	FnExec ViewportExec; FnCauseInput CauseInputEvent; FnExportText ExportText;
	int SubsystemTickSlot = -1;
} Api;

static bool Readable(const void* p, size_t n);
static void* Follow(void* p) {   // follow incremental-link thunks (E9 rel32)
	for (int i = 0; i < 4 && p && Readable(p, 5); i++) {
		BYTE* b = (BYTE*)p;
		if (b[0] != 0xE9) break;
		p = b + 5 + *(INT*)(b + 1);
	}
	return p;
}
static bool Readable(const void* p, size_t n) {
	MEMORY_BASIC_INFORMATION mi;
	if (!VirtualQuery(p, &mi, sizeof(mi))) return false;
	if (mi.State != MEM_COMMIT || (mi.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return false;
	return (BYTE*)p + n <= (BYTE*)mi.BaseAddress + mi.RegionSize;
}

// appUserDir (Core.dll!0x74f90) caches SHGetFolderPathW(CSIDL_PERSONAL) + L"\\Harry Potter\\" in a static buffer
// and calls CreateDirectoryW on it the first time; the ini files, User.ini, SHOT bitmaps and the save path are
// all built from it (appInit Core.dll!0x54be1 `%s%s.ini`, 0x54cf9 `%sUser.ini`; UViewport::Exec SHOT
// `%sShot%04i.bmp`). Its first instruction after the prologue is `cmp word ptr [buf], 0`
// (66 83 3D <buf> 00, Core.dll!0x74fab). We pre-fill that buffer with the overlay directory so the engine never
// touches Documents\Harry Potter and writes its user files straight into the overlay.
static bool PresetUserDir(HMODULE hCore, const std::wstring& Dir) {
	BYTE* f = (BYTE*)Follow((void*)GetProcAddress(hCore, "?appUserDir@@YAPBGXZ"));
	if (!f) return false;
	for (int i = 0; i < 64; i++) {
		if (f[i] == 0x66 && f[i + 1] == 0x83 && f[i + 2] == 0x3D && f[i + 7] == 0x00) {
			TCHAR* Buf = *(TCHAR**)(f + i + 3);
			if (!Readable(Buf, 520)) return false;
			if (Dir.size() >= 259) return false;
			wcscpy(Buf, Dir.c_str());
			LogLine(L"appUserDir buffer at %p preset to %s", Buf, Buf);
			return true;
		}
	}
	return false;
}

// ---------------------------------------------------------------------------------------------------------
// Object helpers (exported reflection API)
// ---------------------------------------------------------------------------------------------------------
static UObject* ObjAt(int i) {
	FArrayRaw& A = *Core.GObjObjects;
	return (i >= 0 && i < A.ArrayNum) ? ((UObject**)A.Data)[i] : nullptr;
}
static const TCHAR* ClassName(UObject* O) { UClass* C = O->GetClass(); return C ? ((UObject*)C)->GetName() : L"?"; }
static std::vector<int> FindObjectsOfClass(const wchar_t* Name) {
	std::vector<int> r;
	for (int i = 0; i < Core.GObjObjects->ArrayNum; i++) {
		UObject* O = ObjAt(i);
		if (O && !_wcsicmp(ClassName(O), Name)) r.push_back(i);
	}
	return r;
}
// Offset of the FExec sub-object inside a UObject-derived instance: the dword whose target vtable's slot 0 is
// the given Exec implementation (UPlayer/UViewport: UObject 0x28 bytes, FOutputDevice vptr +0x28, FExec vptr
// +0x2c - UViewport::Exec subtracts 0x2c from `this`, Engine.dll!0x384520).
static int FindExecSubobject(void* Obj, void* ExecFn, int Max = 0x100) {
	void* Want = Follow(ExecFn);
	for (int o = 4; o < Max; o += 4) {
		void** vp = *(void***)((BYTE*)Obj + o);
		if (!Readable(vp, 4)) continue;
		if (vp[0] == ExecFn || Follow(vp[0]) == Want) return o;
	}
	return -1;
}

// Find a property by name on an object's class chain (TFieldIterator walk, offsets in ue1.h).
static UField* FindProperty(UObject* Obj, const wchar_t* Name) {
	FName N(Name, FNAME_Find);
	if (!N.Index) return nullptr;
	static UClass* PropClass = (UClass*)GetProcAddress(GetModuleHandleW(L"Core.dll"), "?PrivateStaticClass@UProperty@@0VUClass@@A");
	for (BYTE* S = *(BYTE**)((BYTE*)Obj + UOBJECT_CLASS_OFS); S; S = *(BYTE**)(S + UFIELD_SUPERFIELD_OFS))
		for (BYTE* F = *(BYTE**)(S + USTRUCT_CHILDREN_OFS); F; F = *(BYTE**)(F + UFIELD_NEXT_OFS))
			if (*(INT*)(F + UOBJECT_NAME_OFS) == N.Index && ((UObject*)F)->IsA(PropClass)) return (UField*)F;
	return nullptr;
}

// Raw property address (nullptr if the class chain has no such property).
static BYTE* PropAddr(UObject* Obj, const wchar_t* Name) {
	UField* F = FindProperty(Obj, Name);
	return F ? (BYTE*)Obj + *(INT*)((BYTE*)F + UPROPERTY_OFFSET_OFS) : nullptr;
}
// True if the object's class or one of its superclasses has this name (UClass chain via UField::SuperField).
static bool IsAByName(UObject* O, const wchar_t* Name) {
	for (BYTE* C = *(BYTE**)((BYTE*)O + UOBJECT_CLASS_OFS); C; C = *(BYTE**)(C + UFIELD_SUPERFIELD_OFS))
		if (!_wcsicmp(((UObject*)C)->GetName(), Name)) return true;
	return false;
}
// First live object (lowest GObjObjects index) whose class IsA Name (UE1 class defaults are a byte array inside
// the UClass, not separate objects, so they are never matched).
static UObject* FindFirstIsA(const wchar_t* Name, int* OutIndex = nullptr) {
	for (int i = 0; i < Core.GObjObjects->ArrayNum; i++) {
		UObject* O = ObjAt(i);
		if (O && IsAByName(O, Name)) { if (OutIndex) *OutIndex = i; return O; }
	}
	return nullptr;
}
// Current state name: UObject::StateFrame at +0xc, FStateFrame::StateNode at +0x1c (UObject::execGetStateName,
// Core.dll!0x42d90: `this[+0xc] && (s = this[+0xc][+0x1c]) ? s->Name : NAME_None`).
static std::wstring StateName(UObject* O) {
	BYTE* SF = *(BYTE**)((BYTE*)O + 0xc);
	if (!SF || !Readable(SF, 0x20)) return L"None";
	UObject* S = *(UObject**)(SF + 0x1c);
	return S ? S->GetName() : L"None";
}
// ---------------------------------------------------------------------------------------------------------
// Property paths (M3): "Name", "Name[i]", "Name.Member", "Name[i].Member[j]..." - static array elements and struct
// members, resolved once per (class, path) and cached. Layouts: UProperty::ArrayDim +0x34 (UStructProperty::
// ExportTextItem loops `i < Prop[+0x34]`), UStructProperty::Struct +0x5c (same function, Core.dll thunk 0x1ba9:
// `this[+0x5c]` -> children at +0x38), UArrayProperty::Inner +0x5c (UArrayProperty::Link, Core.dll thunk 0x1dd9).
// ---------------------------------------------------------------------------------------------------------
#define UPROPERTY_ARRAYDIM_OFS 0x34
#define USTRUCTPROPERTY_STRUCT_OFS 0x5c
#define UARRAYPROPERTY_INNER_OFS 0x5c
static UField* FindPropertyIn(BYTE* Struct, const wchar_t* Name) {
	FName N(Name, FNAME_Find);
	if (!N.Index) return nullptr;
	static UClass* PropClass = (UClass*)GetProcAddress(GetModuleHandleW(L"Core.dll"), "?PrivateStaticClass@UProperty@@0VUClass@@A");
	for (BYTE* S = Struct; S; S = *(BYTE**)(S + UFIELD_SUPERFIELD_OFS))
		for (BYTE* F = *(BYTE**)(S + USTRUCT_CHILDREN_OFS); F; F = *(BYTE**)(F + UFIELD_NEXT_OFS))
			if (*(INT*)(F + UOBJECT_NAME_OFS) == N.Index && ((UObject*)F)->IsA(PropClass)) return (UField*)F;
	return nullptr;
}
static INT PropOffset(UField* F) { return *(INT*)((BYTE*)F + UPROPERTY_OFFSET_OFS); }
static INT PropElemSize(UField* F) { return *(INT*)((BYTE*)F + UPROPERTY_ELEMENTSIZE_OFS); }
static INT PropArrayDim(UField* F) { return *(INT*)((BYTE*)F + UPROPERTY_ARRAYDIM_OFS); }
// Resolved path: export with ExportText(Prop, Index, Buf, Obj+BaseOfs, Obj+BaseOfs, 0); raw value at
// Obj + BaseOfs + Offset + Index*ElementSize.
struct FPropPath { UField* Prop = nullptr; INT Index = 0; INT BaseOfs = 0; };
static bool ResolvePath(UObject* O, const std::wstring& Path, FPropPath& Out) {
	static std::map<std::pair<void*, std::wstring>, std::pair<bool, FPropPath>> Cache;
	void* Cls = *(void**)((BYTE*)O + UOBJECT_CLASS_OFS);
	auto key = std::make_pair(Cls, Path);
	auto it = Cache.find(key);
	if (it != Cache.end()) { Out = it->second.second; return it->second.first; }
	FPropPath R; bool ok = true;
	BYTE* S = (BYTE*)Cls;
	size_t s = 0;
	while (ok) {
		size_t d = Path.find(L'.', s);
		std::wstring Seg = Path.substr(s, d == std::wstring::npos ? std::wstring::npos : d - s);
		INT Idx = 0;
		size_t b = Seg.find(L'[');
		if (b != std::wstring::npos) { Idx = _wtoi(Seg.c_str() + b + 1); Seg = Seg.substr(0, b); }
		UField* F = S ? FindPropertyIn(S, Seg.c_str()) : nullptr;
		if (!F || Idx < 0 || Idx >= PropArrayDim(F)) { ok = false; break; }
		if (d == std::wstring::npos) { R.Prop = F; R.Index = Idx; break; }
		if (_wcsicmp(ClassName((UObject*)F), L"StructProperty")) { ok = false; break; }
		R.BaseOfs += PropOffset(F) + Idx * PropElemSize(F);
		S = *(BYTE**)((BYTE*)F + USTRUCTPROPERTY_STRUCT_OFS);
		s = d + 1;
	}
	Cache[key] = { ok, R };
	Out = R;
	return ok;
}
static UObject* ViewportActor();
// bDeleteMe / bStatic of an actor via the (shared) Actor property and ExportText ("True"/"False").
static bool ActorFlag(UObject* A, const wchar_t* Name) {
	static std::map<std::wstring, UField*> Props;
	UField*& F = Props[Name];
	if (!F) F = FindProperty(A, Name);
	if (!F) return false;
	TCHAR Buf[64]; Buf[0] = 0;
	Api.ExportText(F, 0, Buf, (BYTE*)A, (BYTE*)A, 0);
	return Buf[0] == L'T';
}
// M4.5 pseudo-path "@Bone:<BoneName>" (trace column or -watch path): the actor's Actor.BonePos(BoneName) (KW native
// 257, `native final function vector BonePos(name Bone)`), called after the tick through Engine.dll's exported
// exec function `AActor::execBonePos` with a hand-made FFrame (vftable Core ??_7FFrame@@6B@, Node +4 = the class,
// Object +8, Code +0xc) whose code is EX_NameConst (0x21) <FName index> EX_EndFunctionParms (0x16) - the bytecode
// the compiler emits for `BonePos('Name')`. Value "X,Y,Z" (%.9g); "<none>" if the name is unknown, "<fault>" if
// the call raised an exception.
typedef void(__thiscall* FnExecBonePos)(UObject*, void* Stack, void* Result);
static FnExecBonePos BonePosExec = nullptr;
static void* FrameVTable = nullptr;
static bool CallBonePosRaw(FnExecBonePos Exec, void* VT, UObject* O, INT NameIndex, FLOAT* R) {
	BYTE Code[16] = { 0x21 }; memcpy(Code + 1, &NameIndex, 4); Code[5] = 0x16; Code[6] = 0x16;
	BYTE Frame[128] = {};
	*(void**)Frame = VT;
	*(void**)(Frame + 4) = *(void**)((BYTE*)O + UOBJECT_CLASS_OFS);
	*(UObject**)(Frame + 8) = O;
	*(BYTE**)(Frame + 0xc) = Code;
	__try { Exec(O, Frame, R); return true; } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
static bool CallBonePos(UObject* O, INT NameIndex, FLOAT* R) {
	if (!BonePosExec) BonePosExec = (FnExecBonePos)GetProcAddress(GetModuleHandleW(L"Engine.dll"), "?execBonePos@AActor@@QAEXAAUFFrame@@QAX@Z");
	if (!FrameVTable) FrameVTable = (void*)GetProcAddress(GetModuleHandleW(L"Core.dll"), "??_7FFrame@@6B@");
	if (!BonePosExec || !FrameVTable) return false;
	return CallBonePosRaw(BonePosExec, FrameVTable, O, NameIndex, R);
}
static std::wstring BonePosText(UObject* O, const wchar_t* Bone) {
	FName N(Bone, FNAME_Find);
	if (!N.Index) return L"<none>";
	FLOAT R[3] = { 0, 0, 0 };
	if (!CallBonePos(O, N.Index, R)) return L"<fault>";
	return Printf(L"%.9g,%.9g,%.9g", R[0], R[1], R[2]);
}
// Live actors of the player's level (ULevel::Actors at +0x2c, XLevel = Actor+0x80), in array order, without
// NULL entries and actors marked bDeleteMe.
static std::vector<UObject*> LevelActors() {
	std::vector<UObject*> r;
	UObject* VA = ViewportActor();
	if (!VA) return r;
	BYTE* L = *(BYTE**)((BYTE*)VA + 0x80);
	if (!L || !Readable(L + 0x2c, 12)) return r;
	FArrayRaw* A = (FArrayRaw*)(L + 0x2c);
	for (int i = 0; i < A->ArrayNum; i++) {
		UObject* O = ((UObject**)A->Data)[i];
		if (O && !ActorFlag(O, L"bDeleteMe")) r.push_back(O);
	}
	return r;
}
// IsA test against a list of class names, cached per UClass.
struct FClassFilter {
	std::vector<std::wstring> Names;
	std::map<void*, bool> Cache;
	void Set(const std::wstring& List) { Names.clear(); Cache.clear(); std::wstring l = List + L","; size_t s = 0, c; while ((c = l.find_first_of(L",+", s)) != std::wstring::npos) { if (c > s) Names.push_back(l.substr(s, c - s)); s = c + 1; } }
	bool Match(UObject* O) {
		void* C = *(void**)((BYTE*)O + UOBJECT_CLASS_OFS);
		auto it = Cache.find(C);
		if (it != Cache.end()) return it->second;
		bool m = false;
		for (auto& n : Names) if (IsAByName(O, n.c_str())) { m = true; break; }
		Cache[C] = m;
		return m;
	}
};
// ULevel::FarMoveActor(Actor, Dest, Test=0, bNoCheck=0) - what AActor::execSetLocation calls through the level's
// vtable (Engine.dll!0x10bef0: XLevel = Actor+0x80, slot +0x90). Script functions with a native index cannot be
// called through ProcessEvent (UObject::ProcessEvent, Core.dll!0x432b0, skips functions with iNative != 0).
typedef UBOOL(__thiscall* FnFarMoveActor)(void* Level, UObject* Actor, FLOAT X, FLOAT Y, FLOAT Z, UBOOL Test, UBOOL NoCheck);
static UBOOL FarMove(UObject* A, FLOAT X, FLOAT Y, FLOAT Z) {
	static FnFarMoveActor F = (FnFarMoveActor)GetProcAddress(GetModuleHandleW(L"Engine.dll"), "?FarMoveActor@ULevel@@UAEHPAVAActor@@VFVector@@HH@Z");
	void* Level = *(void**)((BYTE*)A + 0x80);
	if (!F || !Level) return 0;
	return F(Level, A, X, Y, Z, 0, 0);
}

struct FViewportRef { UObject* Obj = nullptr; int Index = -1; int ExecOfs = -1; } Viewport;
static bool ResolveViewport() {
	if (Viewport.Obj && ObjAt(Viewport.Index) == Viewport.Obj) return true;
	Viewport = FViewportRef();
	auto v = FindObjectsOfClass(L"WindowsViewport");
	if (v.empty()) return false;
	Viewport.Index = v[0]; Viewport.Obj = ObjAt(v[0]);
	Viewport.ExecOfs = FindExecSubobject(Viewport.Obj, (void*)Api.ViewportExec);
	LogLine(L"Viewport: %s (index %i, FExec at +0x%x)", Viewport.Obj->GetFullName(nullptr), Viewport.Index, Viewport.ExecOfs);
	return true;
}
static UBOOL ViewportExec(const wchar_t* Cmd) {
	if (!ResolveViewport() || Viewport.ExecOfs < 0) { LogLine(L"No viewport for command: %s", Cmd); return 0; }
	LogLine(L"Exec: %s", Cmd);
	return Api.ViewportExec((BYTE*)Viewport.Obj + Viewport.ExecOfs, Cmd, **Core.GLog);
}

// ---------------------------------------------------------------------------------------------------------
// Scripted input: "<time> <action> <args>" lines; time = seconds of game time since the first tick, or f<N> for
// a frame number. Actions: press/release/tap <Key>, exec <console command>, shot [name].
// ---------------------------------------------------------------------------------------------------------
static const std::map<std::wstring, int>& KeyNames();
static int KeyCode(const std::wstring& k) {
	const std::map<std::wstring, int>& M = KeyNames();
	for (auto& e : M) if (!_wcsicmp(e.first.c_str(), k.c_str())) return e.second;
	if (k.size() == 1 && iswalnum(k[0])) return towupper(k[0]);
	if (k.size() > 2 && (k[0] == '0') && (k[1] == 'x' || k[1] == 'X')) return (int)wcstol(k.c_str(), nullptr, 16);
	return -1;
}
static std::wstring KeyName(int K) {
	for (auto& e : KeyNames()) if (e.second == K) return e.first;
	if ((K >= '0' && K <= '9') || (K >= 'A' && K <= 'Z')) return std::wstring(1, (wchar_t)K);
	return Printf(L"0x%02x", K);
}
static const std::map<std::wstring, int>& KeyNames() {
	static const std::map<std::wstring, int> M = {
		{L"LeftMouse",1},{L"RightMouse",2},{L"MiddleMouse",4},{L"Backspace",8},{L"Tab",9},{L"Enter",13},{L"Shift",16},
		{L"Ctrl",17},{L"Alt",18},{L"Pause",19},{L"CapsLock",20},{L"Escape",27},{L"Space",32},{L"PageUp",33},
		{L"PageDown",34},{L"End",35},{L"Home",36},{L"Left",37},{L"Up",38},{L"Right",39},{L"Down",40},{L"Insert",45},
		{L"Delete",46},{L"F1",0x70},{L"F2",0x71},{L"F3",0x72},{L"F4",0x73},{L"F5",0x74},{L"F6",0x75},{L"F7",0x76},
		{L"F8",0x77},{L"F9",0x78},{L"F10",0x79},{L"F11",0x7a},{L"F12",0x7b},{L"LShift",0xa0},{L"RShift",0xa1},
		{L"LControl",0xa2},{L"RControl",0xa3},{L"Tilde",0xc0} };
	return M;
}
struct FInputEvent { bool ByFrame; double Time; int Frame; std::wstring Action, Arg; bool Done = false; };
std::vector<FInputEvent> Script;
static bool LoadScript(const std::wstring& Path) {
	FILE* f = _wfopen(Path.c_str(), L"rt, ccs=UTF-8");
	if (!f) return false;
	wchar_t line[1024];
	while (fgetws(line, 1024, f)) {
		std::wstring l = line;
		size_t h = l.find(L'#'); if (h != std::wstring::npos) l = l.substr(0, h);
		wchar_t t[64] = {}, a[64] = {}; int consumed = 0;
		if (swscanf(l.c_str(), L" %63s %63s %n", t, a, &consumed) < 2) continue;
		FInputEvent e;
		e.ByFrame = (t[0] == 'f' || t[0] == 'F');
		e.Frame = e.ByFrame ? _wtoi(t + 1) : 0;
		e.Time = e.ByFrame ? 0 : _wtof(t);
		e.Action = a;
		e.Arg = l.substr(consumed);
		while (!e.Arg.empty() && iswspace(e.Arg.back())) e.Arg.pop_back();
		Script.push_back(e);
	}
	fclose(f);
	return true;
}
std::vector<int> PendingRelease;
// Owner rule (M4.0): the launcher never takes the keyboard focus and never captures, clips, moves or hides the mouse
// cursor. Window.dll (WWindow: CreateWindowEx, ShowWindow, SetFocus/SetForegroundWindow, SetCapture/ClipCursor) and
// WinDrv.dll (UWindowsViewport: OpenWindow ShowWindow/SetForegroundWindow/SetActiveWindow/SetFocus, the mouse capture
// path SetCapture/ClipCursor/SetCursorPos/ShowCursor(FALSE), SystemParametersInfo for the mouse settings) call USER32
// through their import tables; in recording mode (not -realinput) those in-memory IAT entries are redirected here:
// top-level windows get WS_EX_NOACTIVATE and are shown with SW_SHOWNOACTIVATE / SW_SHOWNA, SetWindowPos gets
// SWP_NOACTIVATE, and the focus/capture/cursor calls are counted no-ops. DirectInput is not used (UseDirectInput=False,
// below), and the renderers' DirectDraw cooperative level is windowed (DDSCL_NORMAL) under -window.
static int FocusCalls[16];   // per hooked function, logged at exit
enum { FC_SetForeground, FC_SetActive, FC_SetFocus, FC_SetCapture, FC_ReleaseCapture, FC_ClipCursor, FC_SetCursorPos,
	FC_ShowCursor, FC_SetCursor, FC_ShowWindow, FC_SetWindowPos, FC_CreateWindow, FC_SysParams, FC_Count };
static const wchar_t* FocusCallNames[FC_Count] = { L"SetForegroundWindow", L"SetActiveWindow", L"SetFocus", L"SetCapture",
	L"ReleaseCapture", L"ClipCursor", L"SetCursorPos", L"ShowCursor", L"SetCursor(NULL)", L"ShowWindow", L"SetWindowPos",
	L"CreateWindowEx(top-level)", L"SystemParametersInfo(set)" };
static HWND FakeFocus = nullptr, FakeCapture = nullptr; static int FakeCursorCount = 0;
static BOOL WINAPI NoSetForegroundWindow(HWND) { FocusCalls[FC_SetForeground]++; return TRUE; }
static HWND WINAPI NoSetActiveWindow(HWND h) { FocusCalls[FC_SetActive]++; return GetActiveWindow(); }
static HWND WINAPI NoSetFocus(HWND h) { FocusCalls[FC_SetFocus]++; HWND p = FakeFocus; FakeFocus = h; return p; }
static HWND WINAPI NoSetCapture(HWND h) { FocusCalls[FC_SetCapture]++; HWND p = FakeCapture; FakeCapture = h; return p; }
static BOOL WINAPI NoReleaseCapture() { FocusCalls[FC_ReleaseCapture]++; FakeCapture = nullptr; return TRUE; }
static BOOL WINAPI NoClipCursor(const RECT*) { FocusCalls[FC_ClipCursor]++; return TRUE; }
static BOOL WINAPI NoSetCursorPos(int, int) { FocusCalls[FC_SetCursorPos]++; return TRUE; }
static int WINAPI NoShowCursor(BOOL b) { FocusCalls[FC_ShowCursor]++; return b ? ++FakeCursorCount : --FakeCursorCount; }
static HCURSOR WINAPI NoHideSetCursor(HCURSOR c) { if (!c) { FocusCalls[FC_SetCursor]++; return GetCursor(); } return SetCursor(c); }
static BOOL WINAPI NoActShowWindow(HWND h, int Cmd) {
	FocusCalls[FC_ShowWindow]++;
	switch (Cmd) {
	case SW_SHOW: Cmd = SW_SHOWNA; break;
	case SW_SHOWNORMAL: case SW_RESTORE: case SW_SHOWDEFAULT: case SW_SHOWMAXIMIZED: Cmd = SW_SHOWNOACTIVATE; break;
	case SW_SHOWMINIMIZED: case SW_MINIMIZE: Cmd = SW_SHOWMINNOACTIVE; break;
	}
	return ShowWindow(h, Cmd);
}
static BOOL WINAPI NoActSetWindowPos(HWND h, HWND After, int X, int Y, int W, int H, UINT F) {
	FocusCalls[FC_SetWindowPos]++;
	if (After == HWND_TOPMOST) After = HWND_TOP;   // never above the user's windows either
	return SetWindowPos(h, After, X, Y, W, H, F | SWP_NOACTIVATE);
}
static HWND WINAPI NoActCreateWindowExW(DWORD Ex, LPCWSTR C, LPCWSTR N, DWORD S, int X, int Y, int W, int H, HWND P, HMENU M, HINSTANCE I, LPVOID L) {
	if (!(S & WS_CHILD)) { Ex |= WS_EX_NOACTIVATE | WS_EX_APPWINDOW; Ex &= ~WS_EX_TOPMOST; FocusCalls[FC_CreateWindow]++; }
	return CreateWindowExW(Ex, C, N, S, X, Y, W, H, P, M, I, L);
}
static HWND WINAPI NoActCreateWindowExA(DWORD Ex, LPCSTR C, LPCSTR N, DWORD S, int X, int Y, int W, int H, HWND P, HMENU M, HINSTANCE I, LPVOID L) {
	if (!(S & WS_CHILD)) { Ex |= WS_EX_NOACTIVATE | WS_EX_APPWINDOW; Ex &= ~WS_EX_TOPMOST; FocusCalls[FC_CreateWindow]++; }
	return CreateWindowExA(Ex, C, N, S, X, Y, W, H, P, M, I, L);
}
// System-wide settings the original may change for the mouse/keyboard (mouse acceleration and speed, screen saver,
// accessibility keys): never applied; queries pass through.
static bool IsSpiSet(UINT A) {
	switch (A) {
	case SPI_SETMOUSE: case SPI_SETMOUSESPEED: case SPI_SETSCREENSAVEACTIVE: case SPI_SETSTICKYKEYS:
	case SPI_SETTOGGLEKEYS: case SPI_SETFILTERKEYS: case SPI_SETSCREENSAVERRUNNING: case SPI_SETCURSORS:
	case SPI_SETMOUSETRAILS: case SPI_SETSNAPTODEFBUTTON: case SPI_SETMOUSEBUTTONSWAP: case SPI_SETKEYBOARDSPEED:
	case SPI_SETKEYBOARDDELAY: case SPI_SETSCREENSAVETIMEOUT: case SPI_SETWORKAREA: return true;
	}
	return false;
}
static BOOL WINAPI NoSetSysParamsW(UINT A, UINT U, PVOID P, UINT W) { if (IsSpiSet(A)) { FocusCalls[FC_SysParams]++; return TRUE; } return SystemParametersInfoW(A, U, P, W); }
static BOOL WINAPI NoSetSysParamsA(UINT A, UINT U, PVOID P, UINT W) { if (IsSpiSet(A)) { FocusCalls[FC_SysParams]++; return TRUE; } return SystemParametersInfoA(A, U, P, W); }
static bool PatchImport(HMODULE Mod, const char* Dll, const char* Func, void* NewFn);
static void PatchFocusImports(HMODULE Mod, const wchar_t* Name) {
	struct { const char* F; void* P; } T[] = {
		{ "SetForegroundWindow", (void*)NoSetForegroundWindow }, { "SetActiveWindow", (void*)NoSetActiveWindow },
		{ "SetFocus", (void*)NoSetFocus }, { "SetCapture", (void*)NoSetCapture }, { "ReleaseCapture", (void*)NoReleaseCapture },
		{ "ClipCursor", (void*)NoClipCursor }, { "SetCursorPos", (void*)NoSetCursorPos }, { "ShowCursor", (void*)NoShowCursor },
		{ "SetCursor", (void*)NoHideSetCursor }, { "ShowWindow", (void*)NoActShowWindow }, { "SetWindowPos", (void*)NoActSetWindowPos },
		{ "CreateWindowExW", (void*)NoActCreateWindowExW }, { "CreateWindowExA", (void*)NoActCreateWindowExA },
		{ "SystemParametersInfoW", (void*)NoSetSysParamsW }, { "SystemParametersInfoA", (void*)NoSetSysParamsA } };
	std::wstring Done;
	for (auto& t : T) if (PatchImport(Mod, "USER32.dll", t.F, t.P)) { Done += L" "; Done += std::wstring(t.F, t.F + strlen(t.F)); }
	LogLine(L"No focus/cursor grab: %s USER32 imports redirected:%s", Name, Done.c_str());
}
static void LogFocusCalls() {
	std::wstring s;
	for (int i = 0; i < FC_Count; i++) if (FocusCalls[i]) s += Printf(L" %s=%i", FocusCallNames[i], FocusCalls[i]);
	LogLine(L"No focus/cursor grab: intercepted calls:%s", s.empty() ? L" none" : s.c_str());
}
// Virtual keyboard. UWindowsViewport::UpdateInput (WinDrv.dll!0x96a0) polls GetKeyState for every key each tick:
// it releases any key in its KeyDownTable that is not physically down (0x96a0+: `if (!(GetKeyState(k)&0x8000))
// CauseInputEvent(k, IST_Release)`) and presses keys that are down while the window has focus. We redirect
// WinDrv's import of USER32!GetKeyState (in-memory IAT entry only) to this table, so scripted holds persist and
// the real keyboard cannot disturb a recording.
static BYTE VirtualKeys[256];
static SHORT WINAPI ScriptedGetKeyState(int VKey) { return (VKey >= 0 && VKey < 256 && VirtualKeys[VKey]) ? (SHORT)0x8000 : 0; }
static bool PatchImport(HMODULE Mod, const char* Dll, const char* Func, void* NewFn) {
	BYTE* Base = (BYTE*)Mod;
	auto* Nt = (IMAGE_NT_HEADERS*)(Base + ((IMAGE_DOS_HEADER*)Base)->e_lfanew);
	auto& Dir = Nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
	for (auto* Imp = (IMAGE_IMPORT_DESCRIPTOR*)(Base + Dir.VirtualAddress); Imp->Name; Imp++) {
		if (_stricmp((char*)(Base + Imp->Name), Dll)) continue;
		auto* Names = (IMAGE_THUNK_DATA*)(Base + (Imp->OriginalFirstThunk ? Imp->OriginalFirstThunk : Imp->FirstThunk));
		auto* Iat = (IMAGE_THUNK_DATA*)(Base + Imp->FirstThunk);
		for (; Names->u1.AddressOfData; Names++, Iat++) {
			if (Names->u1.Ordinal & IMAGE_ORDINAL_FLAG) continue;
			if (strcmp((char*)((IMAGE_IMPORT_BY_NAME*)(Base + Names->u1.AddressOfData))->Name, Func)) continue;
			DWORD Old;
			VirtualProtect(&Iat->u1.Function, 4, PAGE_READWRITE, &Old);
			Iat->u1.Function = (DWORD)(DWORD_PTR)NewFn;
			VirtualProtect(&Iat->u1.Function, 4, Old, &Old);
			return true;
		}
	}
	return false;
}
// Random numbers. The game's FRand/Rand go through Core's appFrand/appRand, i.e. the MSVC6 CRT rand() of the main
// thread. Other modules draw from the same sequence: Fire.dll (appRand, spark/fire textures) and Render.dll
// (appFrand). Procedural textures are updated by the renderer with the viewport's real-time clock, so how often they
// draw depends on wall-clock time - and every extra draw shifts the game's next FRand (seen as different idle
// animations/rates in two otherwise identical recordings). We redirect those modules' imports of appRand/appFrand
// to counting wrappers (trace column @Rand), and with -isolaterand=Fire,Render (default for traces: Fire,Render)
// give them a private deterministic generator, so the game's own sequence only advances on game-logic draws.
typedef INT(__cdecl* FnAppRand)();
typedef FLOAT(__cdecl* FnAppFrand)();
struct FRandModule { const wchar_t* Name; bool Patched; bool Isolated; int Calls; DWORD Hold; HMODULE Mod; };
static FRandModule RandModules[] = { { L"Engine", false, false, 0, 1, nullptr }, { L"Render", false, false, 0, 1, nullptr }, { L"Fire", false, false, 0, 1, nullptr }, { L"IpDrv", false, false, 0, 1, nullptr } };
static FnAppRand OrigAppRand = nullptr;
static FnAppFrand OrigAppFrand = nullptr;
static int RandModuleOf(void* Ret) {
	HMODULE M = nullptr;
	if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)Ret, &M)) return -1;
	for (int i = 0; i < _countof(RandModules); i++) if (RandModules[i].Mod == M) return i;
	return -1;
}
static std::map<std::pair<int, DWORD>, int> RandCallers;   // (module, caller RVA) -> calls since last row (-randlog)
static bool RandLog = false;
struct FCallerRange { int Module; DWORD From, To; };
static std::vector<FCallerRange> IsolatedCallers;   // -isolaterandcaller=Engine+0xA-0xB,...
static FRandModule PrivateCallerRand = { L"callers", true, true, 0, 1, nullptr };
static bool CallerIsolated(int i, void* Ret) {
	if (IsolatedCallers.empty() || i < 0) return false;
	DWORD Rva = (DWORD)((BYTE*)Ret - (BYTE*)RandModules[i].Mod);
	for (auto& c : IsolatedCallers) if (c.Module == i && Rva >= c.From && Rva <= c.To) return true;
	return false;
}
static void NoteCaller(int i, void* Ret) { if (RandLog && i >= 0) RandCallers[{ i, (DWORD)((BYTE*)Ret - (BYTE*)RandModules[i].Mod) }]++; }
static INT PrivateRand(FRandModule& R) { R.Hold = R.Hold * 214013u + 2531011u; return (INT)((R.Hold >> 16) & 0x7fff); }   // same LCG as msvcrt rand
static INT __cdecl CountingAppRand() {
	int i = RandModuleOf(_ReturnAddress());
	if (i >= 0) { RandModules[i].Calls++; NoteCaller(i, _ReturnAddress()); if (RandModules[i].Isolated) return PrivateRand(RandModules[i]); if (CallerIsolated(i, _ReturnAddress())) return PrivateRand(PrivateCallerRand); }
	return OrigAppRand();
}
static FLOAT __cdecl CountingAppFrand() {
	int i = RandModuleOf(_ReturnAddress());
	if (i >= 0) { RandModules[i].Calls++; NoteCaller(i, _ReturnAddress()); if (RandModules[i].Isolated) return PrivateRand(RandModules[i]) / 32767.f; if (CallerIsolated(i, _ReturnAddress())) return PrivateRand(PrivateCallerRand) / 32767.f; }
	return OrigAppFrand();
}
// Every CRT rand() Core makes (all appRand/appFrand, including UnrealScript FRand/Rand), attributed to the first
// stack frame outside Core.dll/msvcrt.dll/this exe (column @Rand "crt:<module>=n"; "crt:Core" = script/Core-internal).
typedef int(__cdecl* FnCrtRand)();
static FnCrtRand OrigCrtRand = nullptr;
static std::map<std::wstring, int> CrtRandBy;
static int __cdecl CountingCrtRand() {
	void* Frames[24]; USHORT n = CaptureStackBackTrace(1, 24, Frames, nullptr);
	static HMODULE hCore = GetModuleHandleW(L"Core.dll"), hCrt = GetModuleHandleW(L"msvcrt.dll"), hExe = GetModuleHandleW(nullptr);
	std::wstring Who = L"Core";
	// Draws made anywhere below an isolated call-site range (e.g. script FRand called back from AParticleFX::Update)
	// also use the private generator.
	bool Isolate = false;
	for (USHORT i = 0; i < n && !Isolate; i++) {
		HMODULE M = nullptr;
		if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)Frames[i], &M)) continue;
		for (int k = 0; k < _countof(RandModules); k++) if (RandModules[k].Mod == M && CallerIsolated(k, Frames[i])) { Isolate = true; break; }
	}
	for (USHORT i = 0; i < n; i++) {
		HMODULE M = nullptr;
		if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)Frames[i], &M)) continue;
		if (M == hCore || M == hCrt || M == hExe) continue;
		wchar_t Name[MAX_PATH]; GetModuleFileNameW(M, Name, MAX_PATH);
		const wchar_t* b = wcsrchr(Name, L'\\'); Who = b ? b + 1 : Name;
		if (Who.size() > 4) Who.resize(Who.size() - 4);
		if (RandLog) Who += Printf(L"+0x%x", (unsigned)((BYTE*)Frames[i] - (BYTE*)M));
		break;
	}
	if (Isolate) { CrtRandBy[Who + L"(isolated)"]++; return PrivateRand(PrivateCallerRand); }
	CrtRandBy[Who]++;
	return OrigCrtRand();
}
static void FixFireDep();
static void PatchRandImports(const std::wstring& Isolate) {
	FixFireDep();
	HMODULE C = GetModuleHandleW(L"Core.dll");
	RandLog = Opt.RandLog;
	if (!OrigCrtRand && C) {
		OrigCrtRand = (FnCrtRand)GetProcAddress(GetModuleHandleW(L"msvcrt.dll"), "rand");
		if (OrigCrtRand && PatchImport(C, "MSVCRT.dll", "rand", (void*)CountingCrtRand)) LogLine(L"Random: Core.dll's CRT rand() counted");
	}
	if (!OrigAppRand) {
		OrigAppRand = (FnAppRand)GetProcAddress(C, "?appRand@@YAHXZ");
		OrigAppFrand = (FnAppFrand)GetProcAddress(C, "?appFrand@@YAMXZ");
	}
	for (auto& R : RandModules) {
		if (R.Patched) continue;
		HMODULE M = GetModuleHandleW((std::wstring(R.Name) + L".dll").c_str());
		if (!M) continue;
		R.Patched = true;
		R.Mod = M;
		// -isolaterandcaller=Module+0xRVA,...: individual call sites (return addresses) that get the private generator
		std::wstring CallerList = Opt.IsolateRandCallers + L" ";
		for (wchar_t* t = wcstok(&CallerList[0], L", "); t; t = wcstok(nullptr, L", ")) {
			std::wstring e = t; size_t p = e.find(L'+');
			if (p == std::wstring::npos || _wcsicmp(e.substr(0, p).c_str(), R.Name)) continue;
			std::wstring r = e.substr(p + 1); size_t d = r.find(L'-');
			DWORD a = (DWORD)wcstoul(r.c_str(), nullptr, 16), b = d == std::wstring::npos ? a : (DWORD)wcstoul(r.substr(d + 1).c_str(), nullptr, 16);
			IsolatedCallers.push_back({ (int)(&R - RandModules), a, b });
			LogLine(L"Random: %s.dll callers 0x%x-0x%x isolated (private generator)", R.Name, a, b);
		}
		std::wstring L = L"," + Isolate + L",", N = std::wstring(L",") + R.Name + L",";
		R.Isolated = _wcsicmp(Isolate.c_str(), L"none") && wcsstr(_wcslwr(&L[0]), _wcslwr(&N[0])) != nullptr;
		bool a = PatchImport(M, "Core.dll", "?appRand@@YAHXZ", (void*)CountingAppRand);
		bool f = PatchImport(M, "Core.dll", "?appFrand@@YAMXZ", (void*)CountingAppFrand);
		LogLine(L"Random: %s.dll appRand %s, appFrand %s%s", R.Name, a ? L"counted" : L"-", f ? L"counted" : L"-", R.Isolated ? L" (isolated: private generator)" : L"");
	}
}
// Fire.dll executes code inside its own .data section (RVA 0x15000.., e.g. UFireTexture::ConstantTimeTick jumps to
// 0x16010 - self-modifying inner loops), which Windows' DEP stops with an execute access violation (seen in Lev_Tut1
// when the SpellLearnFX F_spark fire texture is first drawn, and in Lev_Tut2's UWetTexture). We make the module's
// writable data sections executable as well; nothing else changes.
static void FixFireDep() {
	static bool Done = false;
	if (Done) return;
	HMODULE M = GetModuleHandleW(L"Fire.dll");
	if (!M) return;
	Done = true;
	BYTE* Base = (BYTE*)M;
	auto* Nt = (IMAGE_NT_HEADERS*)(Base + ((IMAGE_DOS_HEADER*)Base)->e_lfanew);
	IMAGE_SECTION_HEADER* S = IMAGE_FIRST_SECTION(Nt);
	for (int i = 0; i < Nt->FileHeader.NumberOfSections; i++, S++) {
		if (!(S->Characteristics & IMAGE_SCN_MEM_WRITE) || (S->Characteristics & IMAGE_SCN_MEM_EXECUTE)) continue;
		DWORD Old = 0;
		BOOL ok = VirtualProtect(Base + S->VirtualAddress, S->Misc.VirtualSize, PAGE_EXECUTE_READWRITE, &Old);
		LogLine(L"Fire.dll: section %.8S (RVA 0x%x, 0x%x bytes) made executable: %i", (char*)S->Name, S->VirtualAddress, S->Misc.VirtualSize, ok);
	}
}
static std::wstring RandText() {
	std::wstring s;
	for (auto& R : RandModules) if (R.Calls) { if (!s.empty()) s += L","; s += Printf(L"%s:%i", R.Name, R.Calls); }
	for (auto& c : CrtRandBy) { if (!s.empty()) s += L","; s += Printf(L"crt:%s=%i", c.first.c_str(), c.second); }
	return s;
}
static void ResetRandCounts(int Frame) {
	for (auto& R : RandModules) R.Calls = 0;
	CrtRandBy.clear();
	if (RandLog && !RandCallers.empty()) {
		std::wstring l;
		for (auto& c : RandCallers) l += Printf(L" %s+0x%x:%i", RandModules[c.first.first].Name, c.first.second, c.second);
		LogLine(L"Rand f%i%s", Frame, l.c_str());
	}
	RandCallers.clear();
}

static void SendKey(int Key, EInputAction Action) {
	if (!ResolveViewport()) { LogLine(L"Input: no viewport"); return; }
	VirtualKeys[Key & 0xff] = (Action == IST_Press);
	UBOOL r = Api.CauseInputEvent(Viewport.Obj, Key, Action, 0.f);
	LogLine(L"Input: key 0x%02x %s -> %i", Key, Action == IST_Press ? L"press" : L"release", r);
}
// Mouse movement: UWindowsViewport sends IK_MouseX/IK_MouseY (EInputKey 0xE4/0xE5, stock UE1 UnIn.h) as IST_Axis
// events with the pixel delta; the bindings (User.ini MouseX=Axis aMouseX Speed=6.0) turn them into aMouseX.
static void SendAxis(int Key, FLOAT Delta) {
	if (!ResolveViewport() || Delta == 0) return;
	Api.CauseInputEvent(Viewport.Obj, Key, IST_Axis, Delta);
}
// Keys the script holds must stay in the viewport's key-down table (UInput +0xeb0, reached through
// UWindowsViewport +0x58 - the table UpdateInput, WinDrv.dll!0x96a0, consults). When the window loses focus WinDrv
// resets the input (all keys released) and UpdateInput re-presses held keys only while the window has the focus
// (GetFocus check), so a recording made while the user clicks elsewhere lost "Up" for 12 ticks. Before every tick we
// re-press any scripted key that is missing from the table (logged; counted at exit).
static int KeysRepressed = 0;
static void RestoreHeldKeys() {
	if (!ResolveViewport()) return;
	BYTE* Input = *(BYTE**)((BYTE*)Viewport.Obj + 0x58);
	if (!Input || !Readable(Input + 0xeb0, 256)) return;
	for (int k = 1; k < 255; k++)
		if (VirtualKeys[k] && !Input[0xeb0 + k]) { LogLine(L"Input: key 0x%02x lost (focus change?) - re-pressed", k); SendKey(k, IST_Press); KeysRepressed++; }
}
static FLOAT MouseHold[2] = { 0, 0 };   // "mousehold DX DY": sent before every tick until changed
static std::wstring FrameEvents;         // script events fired before the current tick (trace column @Events)
static std::wstring TickKeys;            // keys/mouse held during the current tick (trace column @Keys), set before the tick
static std::wstring FrameCalls;          // ProcessEvent calls on the traced actor since the last row (trace column @Calls)
static UObject* EventHookObj = nullptr;  // the object whose ProcessEvent is hooked (InstallEventHook)
static std::wstring HeldKeysText() {
	std::wstring s;
	for (int k = 0; k < 256; k++) if (VirtualKeys[k]) { if (!s.empty()) s += L"+"; s += KeyName(k); }
	if (MouseHold[0] != 0 || MouseHold[1] != 0) { if (!s.empty()) s += L"+"; s += Printf(L"Mouse(%g,%g)", MouseHold[0], MouseHold[1]); }
	return s;
}
// The player pawn the input-script actions act on: the first instance of the -trace class (M2 behaviour, default
// harry), or - with -traceisa / a class list - the viewport's actor.
static UObject* PlayerTarget() {
	// M4.0: without -trace the viewport's actor as well (any player class: InvisibleHarry, BroomHarry, HarryL502...)
	if (Opt.TraceIsA || Opt.TraceClass.empty() || Opt.TraceClass.find(L',') != std::wstring::npos) return ViewportActor();
	auto v = FindObjectsOfClass(Opt.TraceClass.empty() ? L"harry" : Opt.TraceClass.c_str());
	return v.empty() ? nullptr : ObjAt(v[0]);
}
// "teleport X Y Z Yaw [CamBack CamUp]": place the player (first -trace class instance, default harry) with
// ULevel::FarMoveActor (= what SetLocation does), set Rotation/ViewRotation/DesiredRotation = (0,Yaw,0) and zero
// Velocity/Acceleration in raw property memory. With CamBack: also FarMove the first BaseCam actor to CamBack
// units behind and CamUp above that point and give it the same yaw, so the follow camera does not have to travel.
static void Teleport(const std::wstring& Arg) {
	FLOAT X = 0, Y = 0, Z = 0, CB = -1, CU = 0; INT Yaw = 0;
	int n = swscanf(Arg.c_str(), L"%f %f %f %d %f %f", &X, &Y, &Z, &Yaw, &CB, &CU);
	if (n < 4) { LogLine(L"teleport: bad arguments '%s'", Arg.c_str()); return; }
	UObject* H = PlayerTarget();
	if (!H) { LogLine(L"teleport: no player"); return; }
	UBOOL ok = FarMove(H, X, Y, Z);
	INT R[3] = { 0, Yaw, 0 };
	for (const wchar_t* p : { L"Rotation", L"ViewRotation", L"DesiredRotation" }) if (BYTE* a = PropAddr(H, p)) memcpy(a, R, 12);
	for (const wchar_t* p : { L"Velocity", L"Acceleration" }) if (BYTE* a = PropAddr(H, p)) memset(a, 0, 12);
	BYTE* L = PropAddr(H, L"Location");
	LogLine(L"teleport: %s -> (%g,%g,%g) yaw %i: FarMoveActor %i, now at (%g,%g,%g)", H->GetName(), X, Y, Z, Yaw, ok,
		L ? ((FLOAT*)L)[0] : 0.f, L ? ((FLOAT*)L)[1] : 0.f, L ? ((FLOAT*)L)[2] : 0.f);
	if (n >= 5 && CB >= 0) {
		if (UObject* C = FindFirstIsA(L"BaseCam")) {
			double a = Yaw * (2.0 * 3.14159265358979323846 / 65536.0);
			FLOAT CX = (FLOAT)(X - cos(a) * CB), CY = (FLOAT)(Y - sin(a) * CB), CZ = Z + CU;
			UBOOL cok = FarMove(C, CX, CY, CZ);
			if (BYTE* a2 = PropAddr(C, L"Rotation")) memcpy(a2, R, 12);
			LogLine(L"teleport: camera %s -> (%g,%g,%g): FarMoveActor %i", C->GetName(), CX, CY, CZ, cok);
		}
	}
}

// M4.0 "trigger <ActorName>" / "trigger tag=<Tag>": call the UnrealScript event Trigger(Other, EventInstigator) of
// that level actor (or of every live level actor with that Tag, in ULevel::Actors order - what Actor.TriggerEvent does)
// with Other = EventInstigator = the player, through the exported AActor::ProcessEvent (Trigger is a script event, not
// a native, so ProcessEvent runs it; parameters = two object references at offsets 0 and 4).
// "call <ActorName|tag=Tag> <Function>": the same for any non-native script function whose parameters are at most two
// object references (e.g. Touch(Other) of a touch-started CutScene, StartPlaying()); both slots get the player.
// Used by the level-flow check to fire a map exit without playing the level; logged as an `input` event row.
static UField* FindFunctionByName(UObject* Obj, const wchar_t* Name) {
	FName N(Name, FNAME_Find);
	if (!N.Index) return nullptr;
	static UClass* FuncClass = (UClass*)GetProcAddress(GetModuleHandleW(L"Core.dll"), "?PrivateStaticClass@UFunction@@0VUClass@@A");
	for (BYTE* S = *(BYTE**)((BYTE*)Obj + UOBJECT_CLASS_OFS); S; S = *(BYTE**)(S + UFIELD_SUPERFIELD_OFS))
		for (BYTE* F = *(BYTE**)(S + USTRUCT_CHILDREN_OFS); F; F = *(BYTE**)(F + UFIELD_NEXT_OFS))
			if (*(INT*)(F + UOBJECT_NAME_OFS) == N.Index && ((UObject*)F)->IsA(FuncClass)) return (UField*)F;
	return nullptr;
}
// M4.8 "callstate": the function as the object's current state sees it (Core's exported UObject::FindFunction, which
// searches the active state first, then the class chain) - e.g. Column.Wobbling.TakeSpellEffect. "call" keeps the
// class-only lookup above so earlier recordings stay reproducible.
static UField* FindFunctionInState(UObject* Obj, const wchar_t* Name) {
	typedef UField*(__thiscall* FnFF)(UObject*, INT NameIndex, INT Global);
	static FnFF FF = (FnFF)GetProcAddress(GetModuleHandleW(L"Core.dll"), "?FindFunction@UObject@@QAEPAVUFunction@@VFName@@H@Z");
	FName N(Name, FNAME_Find);
	if (!N.Index || !FF) return nullptr;
	return FF(Obj, N.Index, 0);
}
static bool GCallInState = false;
static void CallActors(const std::wstring& Arg, const wchar_t* Func) {
	typedef void(__thiscall* FnPE)(UObject*, UObject* Func, void* Parms, void* Result);
	static FnPE PE = (FnPE)GetProcAddress(GetModuleHandleW(L"Engine.dll"), "?ProcessEvent@AActor@@UAEXPAVUFunction@@PAX1@Z");
	UObject* P = ViewportActor();
	bool ByTag = !_wcsnicmp(Arg.c_str(), L"tag=", 4);
	std::wstring Want = ByTag ? Arg.substr(4) : Arg;
	std::vector<UObject*> Hit;
	for (UObject* O : LevelActors()) {
		if (ByTag) {
			TCHAR Buf[256]; Buf[0] = 0;
			if (UField* F = FindProperty(O, L"Tag")) Api.ExportText(F, 0, Buf, (BYTE*)O, (BYTE*)O, 0);
			if (!_wcsicmp(Buf, Want.c_str())) Hit.push_back(O);
		} else if (!_wcsicmp(O->GetName(), Want.c_str())) Hit.push_back(O);
	}
	if (Hit.empty()) { LogLine(L"call: no live actor '%s'", Arg.c_str()); return; }
	for (UObject* O : Hit) {
		UField* Fn = GCallInState ? FindFunctionInState(O, Func) : FindFunctionByName(O, Func);
		if (!Fn || !PE) { LogLine(L"call: %s has no function %s", O->GetName(), Func); continue; }
		BYTE Parms[256] = {};
		*(UObject**)Parms = P; *(UObject**)(Parms + 4) = P;
		LogLine(L"call: %s (%s).%s(%s)", O->GetName(), ClassName(O), Func, P ? P->GetName() : L"None");
		PE(O, (UObject*)Fn, Parms, nullptr);
	}
}

// ---------------------------------------------------------------------------------------------------------
// Screenshots: the engine's SHOT command writes appUserDir()+"Shot%04i.bmp" (= overlay); we convert it to PNG.
// ---------------------------------------------------------------------------------------------------------
static bool BmpToPng(const std::wstring& Bmp, const std::wstring& Png) {
	IWICImagingFactory* F = nullptr; IWICBitmapDecoder* D = nullptr; IWICBitmapFrameDecode* Fr = nullptr;
	IWICStream* S = nullptr; IWICBitmapEncoder* E = nullptr; IWICBitmapFrameEncode* FE = nullptr;
	bool ok = false;
	CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
	if (SUCCEEDED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&F))) &&
		SUCCEEDED(F->CreateDecoderFromFilename(Bmp.c_str(), nullptr, GENERIC_READ, WICDecodeMetadataCacheOnDemand, &D)) &&
		SUCCEEDED(D->GetFrame(0, &Fr)) && SUCCEEDED(F->CreateStream(&S)) &&
		SUCCEEDED(S->InitializeFromFilename(Png.c_str(), GENERIC_WRITE)) &&
		SUCCEEDED(F->CreateEncoder(GUID_ContainerFormatPng, nullptr, &E)) &&
		SUCCEEDED(E->Initialize(S, WICBitmapEncoderNoCache)) && SUCCEEDED(E->CreateNewFrame(&FE, nullptr)) &&
		SUCCEEDED(FE->Initialize(nullptr)) && SUCCEEDED(FE->WriteSource(Fr, nullptr)) && SUCCEEDED(FE->Commit()) &&
		SUCCEEDED(E->Commit())) ok = true;
	if (FE) FE->Release(); if (E) E->Release(); if (S) S->Release(); if (Fr) Fr->Release(); if (D) D->Release(); if (F) F->Release();
	return ok;
}
static std::wstring ShotsDir, TracesDir;
// Window capture (desktop composition) of our viewport window: PrintWindow(PW_RENDERFULLCONTENT) of the largest
// visible top-level window of this process, client area only. Used with -gdishot (e.g. when a renderer's
// ReadPixels does not return the presented image).
static BOOL CALLBACK EnumOurWindows(HWND h, LPARAM lp) {
	DWORD pid; GetWindowThreadProcessId(h, &pid);
	if (pid == GetCurrentProcessId() && IsWindowVisible(h)) {
		RECT r; GetClientRect(h, &r);
		HWND* best = (HWND*)lp; RECT br{};
		if (*best) GetClientRect(*best, &br);
		if (!*best || (r.right * r.bottom > br.right * br.bottom)) *best = h;
	}
	return TRUE;
}
// While a capture runs, the viewport window's paint messages are swallowed (validated, not passed to
// UWindowsViewport's window procedure), so PrintWindow cannot make the engine repaint its normal frame over a frame
// drawn by -view (M4.0: replaces the screen copy, which captured whatever window covered ours).
static WNDPROC CaptureOrigProc = nullptr;
static LRESULT CALLBACK CaptureNoPaintProc(HWND h, UINT m, WPARAM w, LPARAM l) {
	if (m == WM_PAINT) { ValidateRect(h, nullptr); return 0; }
	if (m == WM_PRINT || m == WM_PRINTCLIENT || m == WM_ERASEBKGND || m == WM_NCPAINT) return 0;
	return CallWindowProcW(CaptureOrigProc, h, m, w, l);
}
static bool CaptureWindowPng(const std::wstring& Png, bool ScreenCopyOnly = false) {
	HWND h = nullptr; EnumWindows(EnumOurWindows, (LPARAM)&h);
	if (!h) return false;
	RECT r; GetClientRect(h, &r);
	int W = r.right, H = r.bottom;
	if (W <= 0 || H <= 0) return false;
	HDC wdc = GetDC(h), mdc = CreateCompatibleDC(wdc);
	HBITMAP bm = CreateCompatibleBitmap(wdc, W, H);
	HGDIOBJ old = SelectObject(mdc, bm);
	// PrintWindow(PW_RENDERFULLCONTENT) reads the window's composed content even when other windows cover it; the
	// paint messages it may send are swallowed for the duration. ScreenCopyOnly (-screencopy) copies the visible
	// screen pixels instead (only correct when nothing covers the window).
	BOOL ok = FALSE;
	if (!ScreenCopyOnly) {
		CaptureOrigProc = (WNDPROC)SetWindowLongPtrW(h, GWLP_WNDPROC, (LONG_PTR)CaptureNoPaintProc);
		ok = PrintWindow(h, mdc, PW_CLIENTONLY | 2 /*PW_RENDERFULLCONTENT*/);
		SetWindowLongPtrW(h, GWLP_WNDPROC, (LONG_PTR)CaptureOrigProc);
	}
	if (!ok) {
		HDC sdc = GetDC(nullptr);
		POINT o{ 0, 0 }; ClientToScreen(h, &o);
		ok = BitBlt(mdc, 0, 0, W, H, sdc, o.x, o.y, SRCCOPY);
		ReleaseDC(nullptr, sdc);
	}
	SelectObject(mdc, old);
	bool saved = false;
	IWICImagingFactory* F = nullptr; IWICBitmap* B = nullptr; IWICStream* S = nullptr; IWICBitmapEncoder* E = nullptr; IWICBitmapFrameEncode* FE = nullptr;
	CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
	if (ok && SUCCEEDED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&F))) &&
		SUCCEEDED(F->CreateBitmapFromHBITMAP(bm, nullptr, WICBitmapIgnoreAlpha, &B)) && SUCCEEDED(F->CreateStream(&S)) &&
		SUCCEEDED(S->InitializeFromFilename(Png.c_str(), GENERIC_WRITE)) && SUCCEEDED(F->CreateEncoder(GUID_ContainerFormatPng, nullptr, &E)) &&
		SUCCEEDED(E->Initialize(S, WICBitmapEncoderNoCache)) && SUCCEEDED(E->CreateNewFrame(&FE, nullptr)) && SUCCEEDED(FE->Initialize(nullptr)) &&
		SUCCEEDED(FE->WriteSource(B, nullptr)) && SUCCEEDED(FE->Commit()) && SUCCEEDED(E->Commit())) saved = true;
	if (FE) FE->Release(); if (E) E->Release(); if (S) S->Release(); if (B) B->Release(); if (F) F->Release();
	DeleteObject(bm); DeleteDC(mdc); ReleaseDC(h, wdc);
	return saved;
}
static void TakeShot(int Frame, const std::wstring& Name) {
	if (Opt.GdiShot) {
		std::wstring Base = Name.empty() ? Printf(L"%s_f%05i", Opt.Map.empty() ? L"boot" : Opt.Map.c_str(), Frame) : Name;
		std::wstring Png = ShotsDir + Base + L".png";
		FOverlay::EnsureParentDir(Png);
		LogLine(CaptureWindowPng(Png) ? L"Shot (window capture): saved %s" : L"Shot (window capture) failed: %s", Png.c_str());
		return;
	}
	// Remove stale ShotNNNN.bmp first so the engine writes Shot0000.bmp.
	for (int i = 0; i < 256; i++) { std::wstring p = Overlay.OverlayRoot + Printf(L"Shot%04i.bmp", i); if (!FOverlay::Exists(p)) break; DeleteFileW(p.c_str()); }
	ViewportExec(L"SHOT");
	std::wstring Bmp = Overlay.OverlayRoot + L"Shot0000.bmp";
	if (!FOverlay::Exists(Bmp)) { LogLine(L"Shot: engine wrote no %s", Bmp.c_str()); return; }
	std::wstring Base = Name.empty() ? Printf(L"%s_f%05i", Opt.Map.empty() ? L"boot" : Opt.Map.c_str(), Frame) : Name;
	std::wstring Png = ShotsDir + Base + L".png";
	FOverlay::EnsureParentDir(Png);
	if (BmpToPng(Bmp, Png)) { DeleteFileW(Bmp.c_str()); LogLine(L"Shot: saved %s", Png.c_str()); }
	else { std::wstring Dst = ShotsDir + Base + L".bmp"; MoveFileExW(Bmp.c_str(), Dst.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_COPY_ALLOWED); LogLine(L"Shot: PNG encode failed, saved %s", Dst.c_str()); }
}

// ---------------------------------------------------------------------------------------------------------
// Recorder: per tick, chosen actors' properties via a class-chain property walk + UProperty::ExportText. Struct
// values exported as "(A=..,B=..)" are split into columns; float components are re-read from memory and printed
// with %.9g (exact round trip), int components as integers (UProperty Offset/ElementSize: ue1.h).
// ---------------------------------------------------------------------------------------------------------
struct FTracer {
	std::vector<std::wstring> Props;
	FILE* F = nullptr;
	std::vector<std::wstring> Header;
	struct Target { UObject* Obj; int Index; std::wstring Name; };
	std::vector<Target> Targets;
	int Rows = 0;
	FClassFilter Filter, Exclude;
	int ResolvedFrame = -1;
	std::map<std::wstring, std::wstring> LastVals;   // -tracechanged: "<ptr>:<name>" -> last written column text
	bool Resolve(int Frame = -1) {
		if (Opt.TraceIsA) {
			// every live level actor that IsA one of the classes, in ULevel::Actors order; re-collected once per tick
			if (Frame >= 0 && Frame == ResolvedFrame && !Targets.empty()) return true;
			if (Filter.Names.empty()) Filter.Set(Opt.TraceClass);
			if (Exclude.Names.empty() && !Opt.TraceExclude.empty()) Exclude.Set(Opt.TraceExclude);
			ResolvedFrame = Frame;
			Targets.clear();
			for (UObject* O : LevelActors()) if (Filter.Match(O) && (Exclude.Names.empty() || !Exclude.Match(O))) Targets.push_back(Target{ O, *(INT*)((BYTE*)O + 4), O->GetName() });
			return !Targets.empty();
		}
		for (auto it = Targets.begin(); it != Targets.end();) { if (ObjAt(it->Index) != it->Obj) it = Targets.erase(it); else ++it; }
		if (!Targets.empty()) return true;
		for (int i : FindObjectsOfClass(Opt.TraceClass.c_str())) {
			UObject* O = ObjAt(i);
			std::wstring Full = O->GetFullName(nullptr);
			Targets.push_back(Target{ O, i, O->GetName() });
			LogLine(L"Trace target: %s (index %i)", Full.c_str(), i);
		}
		return !Targets.empty();
	}
	void Split(const std::wstring& Prop, const TCHAR* PropClass, const std::wstring& Text, BYTE* Raw, int Size, std::vector<std::pair<std::wstring, std::wstring>>& Out) {
		std::vector<std::pair<std::wstring, std::wstring>> Sub;
		if (Text.size() > 2 && Text[0] == '(' && Text.back() == ')') {
			std::wstring In = Text.substr(1, Text.size() - 2);
			size_t s = 0;
			while (s < In.size()) {
				size_t c = In.find(L',', s); if (c == std::wstring::npos) c = In.size();
				std::wstring kv = In.substr(s, c - s);
				size_t e = kv.find(L'=');
				if (e == std::wstring::npos) { Sub.clear(); break; }
				Sub.push_back({ kv.substr(0, e), kv.substr(e + 1) });
				s = c + 1;
			}
		}
		if (!Sub.empty() && (int)Sub.size() * 4 == Size) {
			for (size_t k = 0; k < Sub.size(); k++) {
				// Component type: X/Y/Z/W (Vector, Plane) are floats; otherwise float iff the exported text has '.'
				// (ExportText prints whole floats such as -0.0 without a decimal point, so names decide first).
				const std::wstring& N = Sub[k].first;
				bool Flt = N == L"X" || N == L"Y" || N == L"Z" || N == L"W" || Sub[k].second.find(L'.') != std::wstring::npos;
				std::wstring V = Flt ? Printf(L"%.9g", ((float*)Raw)[k]) : Printf(L"%i", ((INT*)Raw)[k]);
				Out.push_back({ Prop + L"." + N, V });
			}
		} else if (Size == 4 && !_wcsicmp(PropClass, L"FloatProperty")) {
			Out.push_back({ Prop, Printf(L"%.9g", *(float*)Raw) });
		} else if (Size == 4 && !_wcsicmp(PropClass, L"IntProperty")) {
			Out.push_back({ Prop, Printf(L"%i", *(INT*)Raw) });
		} else {
			std::wstring q = Text;
			for (auto& ch : q) if (ch == '"') ch = '\'';
			Out.push_back({ Prop, L"\"" + q + L"\"" });
		}
	}
	// One property (or pseudo-column) of an object as CSV columns. Pseudo-columns: @State (current state name),
	// @Keys (keys/mouse the input script holds during this tick), @Events (script events fired before this tick).
	// @Calls (UnrealScript events/functions the engine delivered to the first target through ProcessEvent since the
	// previous row, in order - e.g. PlayerInput;PlayerTick;AnimEnd;Landed). Stage prefixes: see StageOf.
	void Columns(UObject* O, const std::wstring& P, const std::wstring& Prefix, std::vector<std::pair<std::wstring, std::wstring>>& Cols) {
		std::wstring Name = Prefix + P;
		if (!O) { Cols.push_back({ Name, L"\"<no actor>\"" }); return; }
		if (P == L"@State") { Cols.push_back({ Name, L"\"" + StateName(O) + L"\"" }); return; }
		if (!P.compare(0, 6, L"@Bone:")) { Cols.push_back({ Name, L"\"" + BonePosText(O, P.c_str() + 6) + L"\"" }); return; }
		if (P == L"@Keys") { Cols.push_back({ Name, L"\"" + TickKeys + L"\"" }); return; }
		if (P == L"@Events") { std::wstring e = FrameEvents; for (auto& ch : e) if (ch == '"') ch = '\''; Cols.push_back({ Name, L"\"" + e + L"\"" }); return; }
		if (P == L"@Calls") { Cols.push_back({ Name, L"\"" + (O == EventHookObj ? FrameCalls : std::wstring()) + L"\"" }); return; }
		if (P == L"@Rand") { Cols.push_back({ Name, L"\"" + RandText() + L"\"" }); return; }
		if (P == L"@Class") { Cols.push_back({ Name, ClassName(O) }); return; }
		FPropPath PP;
		if (!ResolvePath(O, P, PP)) { Cols.push_back({ Name, L"\"<none>\"" }); return; }
		BYTE* Base = (BYTE*)O + PP.BaseOfs;
		INT Ofs = PropOffset(PP.Prop), Size = PropElemSize(PP.Prop);
		BYTE* Raw = Base + Ofs + PP.Index * Size;
		if (!_wcsicmp(ClassName((UObject*)PP.Prop), L"ArrayProperty")) {
			// dynamic array (KW's array<T>): "N:e0;e1;..." with each element's components comma-separated
			UField* Inner = *(UField**)((BYTE*)PP.Prop + UARRAYPROPERTY_INNER_OFS);
			FArrayRaw* A = (FArrayRaw*)Raw;
			std::wstring V = Printf(L"%i:", A->ArrayNum);
			for (int i = 0; Inner && i < A->ArrayNum; i++) {
				TCHAR Buf[1024]; Buf[0] = 0;
				Api.ExportText(Inner, i, Buf, (BYTE*)A->Data, (BYTE*)A->Data, 0);
				std::vector<std::pair<std::wstring, std::wstring>> E;
				Split(L"e", ClassName((UObject*)Inner), Buf, (BYTE*)A->Data + PropOffset(Inner) + i * PropElemSize(Inner), PropElemSize(Inner), E);
				if (i) V += L";";
				for (size_t k = 0; k < E.size(); k++) { if (k) V += L","; std::wstring s = E[k].second; if (s.size() >= 2 && s[0] == '"') s = s.substr(1, s.size() - 2); V += s; }
			}
			Cols.push_back({ Name, L"\"" + V + L"\"" });
			return;
		}
		TCHAR Buf[2048]; Buf[0] = 0;
		Api.ExportText(PP.Prop, PP.Index, Buf, Base, Base, 0);
		Split(Name, ClassName((UObject*)PP.Prop), Buf, Raw, Size, Cols);
	}
	// -traceextra groups: columns of the first actor that IsA Class, appended to every row as Class.Prop.
	struct Extra { std::wstring Class; std::vector<std::wstring> Props; UObject* Obj = nullptr; int Index = -1; };
	std::vector<Extra> Extras;
	void ParseExtras() {
		for (auto& s : Opt.TraceExtra) {
			size_t c = s.find(L':');
			if (c == std::wstring::npos) { LogLine(L"bad -traceextra=%s (want Class:Prop,Prop)", s.c_str()); continue; }
			Extra E; E.Class = s.substr(0, c);
			std::wstring l = s.substr(c + 1);
			for (wchar_t* t = wcstok(&l[0], L","); t; t = wcstok(nullptr, L",")) E.Props.push_back(t);
			Extras.push_back(E);
		}
	}
	UObject* ResolveExtra(Extra& E) {
		if (E.Obj && ObjAt(E.Index) == E.Obj) return E.Obj;
		E.Obj = FindFirstIsA(E.Class.c_str(), &E.Index);
		if (E.Obj) LogLine(L"Trace extra: %s (index %i)", E.Obj->GetFullName(nullptr), E.Index);
		return E.Obj;
	}
	// Stage columns "<stage>:Prop": pre: = just before UGameEngine::Tick (after this tick's script events);
	// raw: = on entry to the target's PlayerInput event (axes as UInput left them); in: = on entry to its
	// PlayerTick event (after PlayerInput); out: = when PlayerTick returns (after PlayerMove/ProcessMove).
	// raw/in/out come from the ProcessEvent hook (InstallEventHook) and exist for the first target only; a stage
	// not reached in a tick is written as empty fields.
	static bool StageOf(const std::wstring& P, std::wstring& Stage, std::wstring& Prop) {
		size_t c = P.find(L':');
		if (c == std::wstring::npos) return false;
		Stage = P.substr(0, c + 1); Prop = P.substr(c + 1);
		return Stage == L"pre:" || Stage == L"raw:" || Stage == L"in:" || Stage == L"out:";
	}
	std::map<std::wstring, std::vector<std::pair<std::wstring, std::wstring>>> StageVals;   // stage -> columns (first target)
	void SampleStage(UObject* O, const std::wstring& Stage) {
		if (StageVals.count(Stage)) return;   // first occurrence in the tick wins
		auto& V = StageVals[Stage];
		std::wstring St, Pr;
		for (auto& P : Props) if (StageOf(P, St, Pr) && St == Stage) Columns(O, Pr, Stage, V);
	}
	// The object the stage columns (and @Calls) belong to: the first target (M2), or with -traceisa the player.
	UObject* StageObj() { return Opt.TraceIsA ? EventHookObj : (Targets.empty() ? nullptr : Targets[0].Obj); }
	void SamplePre(int Frame) {
		StageVals.clear();
		if (Opt.TraceClass.empty() || Frame < Opt.TraceFrom || !Resolve()) return;
		if (UObject* S = StageObj()) SampleStage(S, L"pre:");
	}
	// -traceisa: column names of a (non-stage) property, from the first current target that has it (fixed once the
	// header is written; a property no target had at that time stays one column).
	std::map<std::wstring, std::vector<std::wstring>> PropCols;
	std::vector<std::wstring> ComputePropColumns(const std::wstring& P) {
		std::vector<std::wstring> N;
		FPropPath PP;
		for (auto& T : Targets) if (P[0] != '@' && ResolvePath(T.Obj, P, PP)) {
			std::vector<std::pair<std::wstring, std::wstring>> Tmp;
			Columns(T.Obj, P, L"", Tmp);
			for (auto& c : Tmp) N.push_back(c.first);
			break;
		}
		if (N.empty()) N.push_back(P);
		return N;
	}
	const std::vector<std::wstring>& PropColumnNames(const std::wstring& P) {
		auto it = PropCols.find(P);
		if (it == PropCols.end()) it = PropCols.emplace(P, ComputePropColumns(P)).first;
		return it->second;
	}
	void Record(int Frame, double Time, double DT) {
		if (Opt.TraceClass.empty() || Frame < Opt.TraceFrom || !Resolve(Frame)) return;
		if (Opt.TraceIsA && !F) for (auto& P : Props) { std::wstring St, Pr; if (!StageOf(P, St, Pr)) PropCols[P] = ComputePropColumns(P); }
		UObject* SObj = StageObj();
		for (size_t ti = 0; ti < Targets.size(); ti++) {
			auto& T = Targets[ti];
			std::vector<std::pair<std::wstring, std::wstring>> Cols;
			std::map<std::wstring, size_t> StageIdx;
			for (auto& P : Props) {
				std::wstring St, Pr;
				if (StageOf(P, St, Pr)) {
					// struct values occupy several columns ("in:Prop.X"...)
					auto it = StageVals.find(St);
					size_t& k = StageIdx[St];
					bool any = false;
					if (T.Obj == SObj && it != StageVals.end()) {
						auto& PV = it->second;
						while (k < PV.size() && (PV[k].first == P || !PV[k].first.compare(0, P.size() + 1, P + L"."))) { Cols.push_back(PV[k++]); any = true; }
					}
					if (!any) {   // not sampled: same column names, empty values
						std::vector<std::pair<std::wstring, std::wstring>> Tmp;
						Columns(T.Obj, Pr, St, Tmp);
						for (auto& c : Tmp) Cols.push_back({ c.first, L"" });
					}
					continue;
				}
				size_t Before = Cols.size();
				Columns(T.Obj, P, L"", Cols);
				if (Opt.TraceIsA && Cols.size() == Before + 1 && Cols.back().second == L"\"<none>\"") {
					// property missing on this class: as many "<none>" columns as the header has for it
					auto& Names = PropColumnNames(P);
					if (Names.size() > 1) { Cols.pop_back(); for (auto& n : Names) Cols.push_back({ n, L"\"<none>\"" }); }
				}
			}
			for (auto& E : Extras) {
				UObject* O = ResolveExtra(E);
				for (auto& P : E.Props) Columns(O, P, E.Class + L".", Cols);
			}
			if (!F) {
				std::wstring Path = TracesDir + (Opt.TraceOut.empty() ? Printf(L"%s_%s.csv", Opt.Map.empty() ? L"boot" : Opt.Map.c_str(), Opt.TraceClass.c_str()) : Opt.TraceOut);
				FOverlay::EnsureParentDir(Path);
				F = _wfopen(Path.c_str(), L"wb");
				if (!F) { LogLine(L"Trace: cannot open %s", Path.c_str()); Opt.TraceClass.clear(); return; }
				LogLine(L"Trace: writing %s", Path.c_str());
				std::wstring H = L"frame,time,dt,actor";
				for (auto& c : Cols) { H += L","; H += c.first; Header.push_back(c.first); }
				fputs(Wide2Utf8(H + L"\n").c_str(), F);
			}
			if (Cols.size() != Header.size()) LogLine(L"Trace: frame %i has %i columns, header %i", Frame, (int)Cols.size(), (int)Header.size());
			std::wstring Vals;
			for (auto& c : Cols) { Vals += L","; Vals += c.second; }
			if (Opt.TraceChanged) {
				// pointer + name: a pointer reused by a later spawn is a new actor (first row written again)
				std::wstring& Last = LastVals[Printf(L"%p:", T.Obj) + T.Name];
				if (Last == Vals) continue;
				Last = Vals;
			}
			std::wstring Row = Printf(L"%i,%.9g,%.9g,%s", Frame, Time, DT, T.Name.c_str()) + Vals;
			fputs(Wide2Utf8(Row + L"\n").c_str(), F);
			Rows++;
		}
	}
	void Close() { if (F) { fclose(F); F = nullptr; LogLine(L"Trace: %i rows", Rows); } }
} Tracer;

// ---------------------------------------------------------------------------------------------------------
// Event log (M3, -eventsout / -watch): one CSV row per discrete event,
//   frame,time,kind,actor,class,key,value
// kinds: present (dynamic actors at the first logged tick), spawn, destroy (level actor list changes, all classes),
//        init/set (a -watch value first seen / changed), snap (a -watch "!" value, written with the other changes of
//        that actor in that tick), playsound / stopsound (every AActor::execPlaySound/execStopSound call: key = the
//        sound when the first parameter is a constant or a variable, value = calling script function), hear (the
//        player's ClientHearSound event = a sound that passed the engine's hearing test: source actor, sound, slot,
//        volume, radius, pitch, location).
// Rows written during a tick (sounds) carry that tick's frame; watch rows are written after the tick.
// ---------------------------------------------------------------------------------------------------------
static int CurFrame = 0;
static int LevelChangeFrame = -1;   // first tick whose level differs from the start level (-exitafterlevel)
static int EventsFrom() { return Opt.EventsFrom >= 0 ? Opt.EventsFrom : Opt.TraceFrom; }
static double CurTime = 0;
static std::wstring CsvQuote(const std::wstring& s) {
	if (s.find_first_of(L",\"\r\n") == std::wstring::npos) return s;
	std::wstring q = L"\"";
	for (wchar_t c : s) { if (c == '"') q += L"\"\""; else if (c == '\r' || c == '\n') q += L' '; else q += c; }
	return q + L"\"";
}
static std::wstring ObjName(UObject* O) { return O ? std::wstring(O->GetName()) : std::wstring(L"None"); }
static std::wstring ObjPath(UObject* O) {   // Package.Group.Name of an object (GetFullName minus the class prefix)
	if (!O) return L"None";
	std::wstring f = O->GetFullName(nullptr);
	size_t sp = f.find(L' ');
	return sp == std::wstring::npos ? f : f.substr(sp + 1);
}
struct FEventLog {
	FILE* F = nullptr;
	bool Enabled = false;
	int Rows = 0;
	void Open() {
		if (F || !Enabled) return;
		std::wstring Name = Opt.EventsOut;
		if (Name.empty()) {
			std::wstring T = Opt.TraceOut.empty() ? Printf(L"%s_trace.csv", Opt.Map.empty() ? L"boot" : Opt.Map.c_str()) : Opt.TraceOut;
			size_t d = T.rfind(L'.');
			Name = (d == std::wstring::npos ? T : T.substr(0, d)) + L"_events.csv";
		}
		std::wstring Path = TracesDir + Name;
		FOverlay::EnsureParentDir(Path);
		F = _wfopen(Path.c_str(), L"wb");
		if (!F) { LogLine(L"Events: cannot open %s", Path.c_str()); Enabled = false; return; }
		LogLine(L"Events: writing %s", Path.c_str());
		fputs("frame,time,kind,actor,class,key,value\n", F);
	}
	void Row(const wchar_t* Kind, UObject* Actor, const std::wstring& Key, const std::wstring& Value) {
		RowNamed(Kind, ObjName(Actor), Actor ? ClassName(Actor) : L"", Key, Value);
	}
	void RowNamed(const wchar_t* Kind, const std::wstring& Actor, const std::wstring& Class, const std::wstring& Key, const std::wstring& Value) {
		if (!Enabled || CurFrame < EventsFrom()) return;
		Open();
		if (!F) return;
		std::wstring R = Printf(L"%i,%.9g,%s,", CurFrame, CurTime, Kind) + CsvQuote(Actor) + L"," + CsvQuote(Class) + L"," + CsvQuote(Key) + L"," + CsvQuote(Value) + L"\n";
		fputs(Wide2Utf8(R).c_str(), F);
		Rows++;
	}
	void Close() { if (F) { fclose(F); F = nullptr; LogLine(L"Events: %i rows", Rows); } }
} Events;

// -watch=Class[+Class]:Path,Path,...: every live level actor that IsA one of the classes; each path is exported
// after every tick and logged when its text changes (Path syntax as the trace columns, incl. @State; "!Path" = only
// written as a snapshot when the actor is first seen or its watched @State changed in that tick, e.g. a 500-entry
// array read on entering a state).
struct FWatcher {
	struct Group { FClassFilter Filter; std::vector<std::wstring> Paths; std::vector<bool> Snap; };
	std::vector<Group> Groups;
	std::map<std::wstring, std::wstring> Prev;   // "<ptr>:<name>|<path>" -> last text
	std::map<std::wstring, std::wstring> SnapState;   // "<group>|<ptr>:<name>|" -> @State seen by that group
	std::map<UObject*, std::wstring> Live;       // actor -> "<name>" (spawn/destroy)
	std::vector<UObject*> LiveOrder;             // previous tick's actors in ULevel::Actors order
	bool First = true;
	void* LastLevel = nullptr;
	void Parse() {
		for (auto& s : Opt.Watch) {
			size_t c = s.find(L':');
			if (c == std::wstring::npos) { LogLine(L"bad -watch=%s (want Class:Path,Path)", s.c_str()); continue; }
			Group G; G.Filter.Set(s.substr(0, c));
			std::wstring l = s.substr(c + 1) + L",";
			size_t a = 0, b;
			while ((b = l.find(L',', a)) != std::wstring::npos) {
				std::wstring p = l.substr(a, b - a); a = b + 1;
				if (p.empty()) continue;
				bool snap = p[0] == '!';
				G.Paths.push_back(snap ? p.substr(1) : p); G.Snap.push_back(snap);
			}
			Groups.push_back(G);
		}
	}
	static std::wstring Text(UObject* O, const std::wstring& P) {
		std::vector<std::pair<std::wstring, std::wstring>> Cols;
		Tracer.Columns(O, P, L"", Cols);
		std::wstring v;
		for (size_t i = 0; i < Cols.size(); i++) {
			std::wstring s = Cols[i].second;
			if (s.size() >= 2 && s[0] == '"' && s.back() == '"') s = s.substr(1, s.size() - 2);
			if (i) v += L",";
			v += s;
		}
		return v;
	}
	void Tick() {
		if (!Events.Enabled || CurFrame < EventsFrom()) return;
		std::vector<UObject*> Actors = LevelActors();
		// level change (e.g. CutScene CHANGELEVEL -> ServerTravel): one "level" row, then the new level's dynamic
		// actors as "present" rows like at the first tick (no spawn/destroy rows for the swap itself)
		UObject* VA = ViewportActor();
		void* Lvl = VA ? *(void**)((BYTE*)VA + 0x80) : nullptr;
		if (Lvl != LastLevel) {
			if (LastLevel && Lvl && LevelChangeFrame < 0) LevelChangeFrame = CurFrame;
			if (LastLevel && Lvl) { Events.Row(L"level", VA, ObjPath(*(UObject**)((BYTE*)Lvl + 0x18)), Printf(L"%i actors", (int)Actors.size())); Live.clear(); LiveOrder.clear(); First = true; }
			LastLevel = Lvl;
		}
		// spawn / destroy (any class)
		// Live/Now: actor -> "name|class"
		std::map<UObject*, std::wstring> Now;
		// ParticleFX actors (presentation) end when their particles die, which depends on how often they are drawn
		// (the particle code's random draws are isolated, see "Random numbers") - their destroy rows would differ
		// between runs, so they are not logged (marked "|fx").
		static FClassFilter Fx; if (Fx.Names.empty()) Fx.Set(L"ParticleFX");
		for (UObject* O : Actors) Now[O] = std::wstring(O->GetName()) + L"|" + ClassName(O) + (Fx.Match(O) ? L"|fx" : L"");
		auto Destroyed = [](const std::wstring& nc) {
			if (nc.size() > 3 && !nc.compare(nc.size() - 3, 3, L"|fx")) return;
			size_t b = nc.find(L'|'); Events.RowNamed(L"destroy", nc.substr(0, b), nc.substr(b + 1), L"", L"");
		};
		for (UObject* O : Actors) {
			auto it = Live.find(O);
			if (it != Live.end() && it->second == Now[O]) continue;
			if (it != Live.end()) Destroyed(it->second);   // pointer reused within one tick
			if (First) { if (!ActorFlag(O, L"bStatic") && !IsAByName(O, L"Brush")) Events.Row(L"present", O, L"", Text(O, L"Location")); }
			else Events.Row(L"spawn", O, Text(O, L"Owner"), Text(O, L"Location"));
		}
		// destroyed: in the previous tick's ULevel::Actors order (not pointer order, which differs between runs)
		for (UObject* O : LiveOrder) if (!Now.count(O)) Destroyed(Live[O]);
		Live.swap(Now);
		LiveOrder = Actors;
		First = false;
		// watched values
		// Values are keyed per actor+path (a path watched by two groups an actor matches, e.g. Trigger and
		// SpellLearnTrigger, is logged once); the snapshot trigger keeps its own per-group copy of @State.
		for (size_t gi = 0; gi < Groups.size(); gi++) for (UObject* O : Actors) {
			auto& G = Groups[gi];
			if (!G.Filter.Match(O)) continue;
			std::wstring K = Printf(L"%p:", O) + O->GetName() + L"|";
			bool Changed = false;
			for (size_t i = 0; i < G.Paths.size(); i++) {
				if (G.Snap[i]) continue;
				std::wstring v = Text(O, G.Paths[i]);
				auto it = Prev.find(K + G.Paths[i]);
				if (it == Prev.end()) { Prev[K + G.Paths[i]] = v; Events.Row(L"init", O, G.Paths[i], v); }
				else if (it->second != v) { it->second = v; Events.Row(L"set", O, G.Paths[i], v); }
				if (G.Paths[i] == L"@State") {
					auto st = SnapState.find(Printf(L"%i|", (int)gi) + K);
					if (st == SnapState.end()) { SnapState[Printf(L"%i|", (int)gi) + K] = v; Changed = true; }
					else if (st->second != v) { st->second = v; Changed = true; }
				}
			}
			if (Changed) for (size_t i = 0; i < G.Paths.size(); i++) if (G.Snap[i]) Events.Row(L"snap", O, G.Paths[i], Text(O, G.Paths[i]));
		}
	}
} Watcher;

// Sound calls. PlaySound (native 264) and StopSound (native 568) are reached from script through GNatives (Core
// export); we wrap the two entries. The wrapper only reads the first parameter's bytecode without evaluating it
// (EX_ObjectConst 0x20 + object pointer, EX_LocalVariable 0x00 / EX_InstanceVariable 0x01 + property pointer, read
// from Stack.Locals / Stack.Object; anything else is logged as "?opNN"), logs, and calls the original exec function
// unchanged. FFrame: Node +4, Object +8, Code +0xc, Locals +0x10 (AActor::execPlaySound, Engine.dll!0x10ace0, reads
// `Stack+8` as the context and `Stack+0xc` as the code pointer).
typedef void(__thiscall* FnExecNative)(UObject* This, void* Stack, void* Result);
static FnExecNative OrigExecPlaySound = nullptr, OrigExecStopSound = nullptr;
static std::wstring PeekObjectParam(BYTE* Stack, std::wstring* SlotOut) {
	BYTE* Code = *(BYTE**)(Stack + 0xc);
	if (!Code || !Readable(Code, 6)) return L"?";
	UObject* O = nullptr; bool Known = true;
	switch (Code[0]) {
	case 0x20: O = *(UObject**)(Code + 1); break;
	case 0x00: { UField* P = *(UField**)(Code + 1); BYTE* L = *(BYTE**)(Stack + 0x10); O = (P && L) ? *(UObject**)(L + PropOffset(P)) : nullptr; break; }
	case 0x01: { UField* P = *(UField**)(Code + 1); BYTE* Ob = *(BYTE**)(Stack + 0x8); O = (P && Ob) ? *(UObject**)(Ob + PropOffset(P)) : nullptr; break; }
	case 0x2a: O = nullptr; break;   // EX_NoObject
	default: Known = false;
	}
	if (!Known) return Printf(L"?op%02x", Code[0]);
	if (SlotOut && Code[0] != 0x2a && Readable(Code + 5, 2)) {
		// second parameter: EX_ByteConst 0x24 + byte (ESoundSlot), EX_Nothing 0x0b (default), else unknown
		if (Code[5] == 0x24) *SlotOut = Printf(L"slot=%i", Code[6]);
		else if (Code[5] == 0x0b || Code[5] == 0x16) *SlotOut = L"slot=default";
		else *SlotOut = Printf(L"slot=?op%02x", Code[5]);
	}
	return ObjPath(O);
}
static std::wstring FrameFunction(BYTE* Stack) { UObject* N = *(UObject**)(Stack + 4); return N ? ObjPath(N) : L"?"; }
static void __fastcall WrapExecPlaySound(UObject* This, void*, void* Stack, void* Result) {
	std::wstring Slot;
	std::wstring S = PeekObjectParam((BYTE*)Stack, &Slot);
	Events.Row(L"playsound", This, S, L"fn=" + FrameFunction((BYTE*)Stack) + (Slot.empty() ? L"" : L" " + Slot));
	OrigExecPlaySound(This, Stack, Result);
}
static void __fastcall WrapExecStopSound(UObject* This, void*, void* Stack, void* Result) {
	std::wstring Slot;
	std::wstring S = PeekObjectParam((BYTE*)Stack, &Slot);
	Events.Row(L"stopsound", This, S, L"fn=" + FrameFunction((BYTE*)Stack) + (Slot.empty() ? L"" : L" " + Slot));
	OrigExecStopSound(This, Stack, Result);
}
static void PatchSoundNatives() {
	HMODULE C = GetModuleHandleW(L"Core.dll"), E = GetModuleHandleW(L"Engine.dll");
	void** GNatives = (void**)GetProcAddress(C, "?GNatives@@3PAP8UObject@@AEXAAUFFrame@@QAX@ZA");
	void* Play = Follow((void*)GetProcAddress(E, "?execPlaySound@AActor@@QAEXAAUFFrame@@QAX@Z"));
	void* Stop = Follow((void*)GetProcAddress(E, "?execStopSound@AActor@@QAEXAAUFFrame@@QAX@Z"));
	if (!GNatives || !Play || !Stop) { LogLine(L"Sound hooks: exports missing"); return; }
	for (int i = 0; i < 4096; i++) {
		if (!GNatives[i]) continue;
		void* f = Follow(GNatives[i]);
		if (f == Play && !OrigExecPlaySound) { OrigExecPlaySound = (FnExecNative)GNatives[i]; GNatives[i] = (void*)WrapExecPlaySound; LogLine(L"Sound hooks: GNatives[%i] = execPlaySound wrapped", i); }
		else if (f == Stop && !OrigExecStopSound) { OrigExecStopSound = (FnExecNative)GNatives[i]; GNatives[i] = (void*)WrapExecStopSound; LogLine(L"Sound hooks: GNatives[%i] = execStopSound wrapped", i); }
	}
}
// The player's ClientHearSound(Actor, Id, Sound, SoundLocation, Parameters) event parameters (Pawn.uc order; Id =
// ObjectIndex*16 + Slot*2 + bNoOverride, Parameters = (Volume*100, Radius, Pitch*100) - AActor::execPlaySound,
// Engine.dll!0x10ace0; APawn::execClientHearSound reads them back the same way, Engine.dll!0x107c10).
static void LogHearSound(UObject* Hearer, BYTE* Parms) {
	UObject* Src = *(UObject**)Parms; INT Id = *(INT*)(Parms + 4); UObject* S = *(UObject**)(Parms + 8);
	FLOAT* L = (FLOAT*)(Parms + 0xc); FLOAT* P = (FLOAT*)(Parms + 0x18);
	Events.Row(L"hear", Src, ObjPath(S), Printf(L"slot=%i nooverride=%i vol=%.9g radius=%.9g pitch=%.9g loc=%.9g,%.9g,%.9g id=%i hearer=%s",
		(Id >> 1) & 7, Id & 1, P[0] * 0.01f, P[1], P[2] * 0.01f, L[0], L[1], L[2], Id, Hearer->GetName()));
}

// ProcessEvent hook on the first trace target. The engine enters UnrealScript events through the virtual
// UObject::ProcessEvent (vtable slot 4 for actors: APawn::Mount calls `(*vtbl+0x10)(Function, Parms, 0)` right
// after FindFunctionChecked, Engine.dll!0xebc90). We give the one traced object a private copy of its C++ vtable
// with that slot redirected, record the event names (@Calls) and sample the raw:/in:/out: stage columns around
// PlayerInput and PlayerTick. The original function runs unchanged, so the simulation is not affected.
typedef void(__thiscall* FnProcessEvent)(UObject*, UObject* Func, void* Parms, void* Result);
static FnProcessEvent OrigProcessEvent = nullptr;
static void __fastcall HookedProcessEvent(UObject* This, void* /*edx*/, UObject* Func, void* Parms, void* Result) {
	const TCHAR* N = nullptr;
	if (This == EventHookObj && Func) {
		N = Func->GetName();
		if (!FrameCalls.empty()) FrameCalls += L";";
		FrameCalls += N;
		if (!_wcsicmp(N, L"PlayerInput")) Tracer.SampleStage(This, L"raw:");
		else if (!_wcsicmp(N, L"PlayerTick")) Tracer.SampleStage(This, L"in:");
		else if (!_wcsicmp(N, L"ClientHearSound") && Parms) LogHearSound(This, (BYTE*)Parms);
	}
	OrigProcessEvent(This, Func, Parms, Result);
	if (N && !_wcsicmp(N, L"PlayerTick")) Tracer.SampleStage(This, L"out:");
}
static void InstallEventHook(UObject* O) {
	if (EventHookObj == O || !O) return;
	void** Vt = *(void***)O;
	void* Want = Follow((void*)GetProcAddress(GetModuleHandleW(L"Engine.dll"), "?ProcessEvent@AActor@@UAEXPAVUFunction@@PAX1@Z"));
	int Slot = -1;
	for (int i = 0; i < 16 && Slot < 0; i++) if (Follow(Vt[i]) == Want) Slot = i;
	if (Slot < 0) { LogLine(L"Event hook: AActor::ProcessEvent not found in %s's vtable", O->GetName()); return; }
	const int N = 512;
	void** Copy = (void**)VirtualAlloc(nullptr, (N + 1) * sizeof(void*), MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
	Copy[0] = Vt[-1];   // RTTI complete object locator
	for (int i = 0; i < N; i++) Copy[i + 1] = Readable(Vt + i, 4) ? Vt[i] : nullptr;
	OrigProcessEvent = (FnProcessEvent)Vt[Slot];
	Copy[Slot + 1] = (void*)HookedProcessEvent;
	*(void***)O = Copy + 1;
	EventHookObj = O;
	LogLine(L"Event hook: %s ProcessEvent (vtable slot %i) hooked", O->GetName(), Slot);
}

// -cam=X,Y,Z,Pitch,Yaw,Roll: write the player's Location/Rotation/ViewRotation directly (raw property memory).
static void ApplyCam() {
	UObject* O = PlayerTarget();
	if (!O) return;
	auto Prop = [&](const wchar_t* N) -> BYTE* {
		UField* F = FindProperty(O, N);
		return F ? (BYTE*)O + *(INT*)((BYTE*)F + UPROPERTY_OFFSET_OFS) : nullptr;
	};
	if (BYTE* L = Prop(L"Location")) memcpy(L, Opt.Cam, 12);
	INT R[3] = { (INT)Opt.Cam[3], (INT)Opt.Cam[4], (INT)Opt.Cam[5] };
	if (BYTE* p = Prop(L"Rotation")) memcpy(p, R, 12);
	if (BYTE* p = Prop(L"ViewRotation")) memcpy(p, R, 12);
}

// ---------------------------------------------------------------------------------------------------------
// Lighting reference (M1): dump the original FLightManager's lightmaps, and render a view of our choosing.
// Render.dll layouts (all from the Ghidra decompile of HP1 Render.dll, see docs\specs\ue1-lighting.md):
//   FSceneNode: Viewport +0, Level +4 (URender::CreateMasterFrame Render.dll!0x20030).
//   ULevel: Actors.Data +0x2c, Model +0x98 (FLightManager::SetupForSurf Render.dll!0x77e0).
//   UModel: Vectors.Data +0x78, Points.Data +0x88, Surfs.Data +0x98 (FBspSurf 0x40 bytes: pBase +8, vNormal +0xc,
//     vTextureU +0x10, vTextureV +0x14, iLightMap +0x18 - URender::DrawFrame Render.dll!0x251b0),
//     NumZones +0x100, Zones[64] +0x104 stride 0x18 (ZoneActor first - UModel::PointRegion Engine.dll!0x12bf50).
//   FBspDrawList: iSurf +4, PolyFlags +0x10, Zone +0x34, Volumetrics +0x40, DynamicLights +0x48 (SetupForSurf).
//   GLightManager vtable: 3 SetupForSurf(Frame, FacetCoords&, Draw, LightMap*&, FogMap*&, Merged), 4 FinishSurf
//     (vtable at Render.dll 0x386d4, installed by Render.dll!0xa800).
//   FTextureInfo: UClamp +0x38, VClamp +0x3c, Mips[0] +0x50 -> {Data +0, USize +4}; texels are BGRA 7-bit dwords.
//   AActor: bHidden = bit 1 of +0x28; Viewport->Actor +0x30; LevelInfo.TimeSeconds +0x3b4.
// ---------------------------------------------------------------------------------------------------------
struct FVecArg { FLOAT X, Y, Z; };
struct FRotArg { INT Pitch, Yaw, Roll; };
struct FPlaneArg { FLOAT X, Y, Z, W; };
typedef void* (__thiscall* FnCreateMasterFrame)(void* This, void* Viewport, FVecArg Loc, FRotArg Rot, void* Bounds);
typedef void(__thiscall* FnThisOnly)(void* This);
typedef void(__thiscall* FnThisPtr)(void* This, void* P);
typedef INT(__thiscall* FnVpLock)(void* This, FPlaneArg FlashScale, FPlaneArg FlashFog, FPlaneArg ScreenClear, DWORD Flags, BYTE* HitData, INT* HitSize);
typedef void(__thiscall* FnVpUnlock)(void* This, INT Blit);
typedef void(__thiscall* FnSetupForSurf)(void* This, void* Frame, FLOAT* FacetCoords, BYTE* Draw, void** LightMap, void** FogMap, INT Merged);
struct FRenderApi {
	void** GRender = nullptr; void** GLightManager = nullptr;
	FnCreateMasterFrame CreateMasterFrame = nullptr; FnThisOnly FinishMasterFrame = nullptr; FnThisPtr DrawWorld = nullptr;
	FnVpLock Lock = nullptr; FnVpUnlock Unlock = nullptr;
	bool Resolve() {
		if (CreateMasterFrame) return true;
		HMODULE R = GetModuleHandleW(L"Render.dll"), W = GetModuleHandleW(L"WinDrv.dll");
		if (!R || !W) return false;
		GRender = (void**)GetProcAddress(R, "?GRender@@3PAVURender@@A");
		GLightManager = (void**)GetProcAddress(R, "?GLightManager@@3PAVFLightManagerBase@@A");
		CreateMasterFrame = (FnCreateMasterFrame)GetProcAddress(R, "?CreateMasterFrame@URender@@UAEPAUFSceneNode@@PAVUViewport@@VFVector@@VFRotator@@PAUFScreenBounds@@@Z");
		FinishMasterFrame = (FnThisOnly)GetProcAddress(R, "?FinishMasterFrame@URender@@UAEXXZ");
		DrawWorld = (FnThisPtr)GetProcAddress(R, "?DrawWorld@URender@@UAEXPAUFSceneNode@@@Z");
		Lock = (FnVpLock)GetProcAddress(W, "?Lock@UWindowsViewport@@UAEHVFPlane@@00KPAEPAH@Z");
		Unlock = (FnVpUnlock)GetProcAddress(W, "?Unlock@UWindowsViewport@@UAEXH@Z");
		bool ok = GRender && GLightManager && CreateMasterFrame && FinishMasterFrame && DrawWorld && Lock && Unlock && *GRender && *GLightManager;
		if (!ok) { LogLine(L"Render API: missing exports"); CreateMasterFrame = nullptr; }
		return ok;
	}
} RenderApi;

static UObject* ViewportActor() { return ResolveViewport() ? *(UObject**)((BYTE*)Viewport.Obj + 0x30) : nullptr; }

// -lmdump=F -lmsurfs=<file "iSurf zone" per line> [-lmdumpname=name]: call the original light manager for each
// listed surface and write work\ref\hp1\lightmaps\<name>.bin:
//   "LMD1", INT count, FLOAT TimeSeconds, then per record INT iSurf, INT zone, INT UClamp, INT VClamp,
//   UClamp*VClamp DWORDs (BGRA, 7-bit per channel).
static void DumpLightmaps(int Frame) {
	if (!RenderApi.Resolve() || !ResolveViewport()) { LogLine(L"lmdump: render API or viewport unavailable"); return; }
	std::vector<std::pair<int, int>> Req;
	if (FILE* f = _wfopen(Opt.LmSurfs.c_str(), L"rt")) { int s, z; while (fwscanf(f, L"%d %d", &s, &z) == 2) Req.push_back({ s, z }); fclose(f); }
	if (Req.empty()) { LogLine(L"lmdump: no surfaces in %s", Opt.LmSurfs.c_str()); return; }
	void* Render = *RenderApi.GRender;
	BYTE* Frm = (BYTE*)RenderApi.CreateMasterFrame(Render, Viewport.Obj, FVecArg{ 0, 0, 0 }, FRotArg{ 0, 0, 0 }, nullptr);
	BYTE* Level = *(BYTE**)(Frm + 4);
	BYTE* Model = *(BYTE**)(Level + 0x98);
	BYTE* LevelInfo = **(BYTE***)(Level + 0x2c);
	BYTE* Vectors = *(BYTE**)(Model + 0x78); BYTE* Points = *(BYTE**)(Model + 0x88); BYTE* Surfs = *(BYTE**)(Model + 0x98);
	INT NumZones = *(INT*)(Model + 0x100);
	FLOAT Time = *(FLOAT*)(LevelInfo + 0x3b4);
	std::wstring Name = Opt.LmDumpName.empty() ? Printf(L"%s_f%05i", Opt.Map.c_str(), Frame) : Opt.LmDumpName;
	std::wstring Path = Overlay.OverlayRoot + L"..\\lightmaps\\" + Name + L".bin";
	Path = FullPath(Path);
	FOverlay::EnsureParentDir(Path);
	FILE* F = _wfopen(Path.c_str(), L"wb");
	if (!F) { LogLine(L"lmdump: cannot write %s", Path.c_str()); RenderApi.FinishMasterFrame(Render); return; }
	INT Count = 0;
	fwrite("LMD1", 1, 4, F); fwrite(&Count, 4, 1, F); fwrite(&Time, 4, 1, F);
	void* LM = *RenderApi.GLightManager;
	void** Vt = *(void***)LM;
	for (auto& r : Req) {
		BYTE* Surf = Surfs + r.first * 0x40;
		if (*(INT*)(Surf + 0x18) == -1) continue;
		FLOAT C[12];
		memcpy(C + 0, Points + *(INT*)(Surf + 0x08) * 12, 12);
		memcpy(C + 3, Vectors + *(INT*)(Surf + 0x10) * 12, 12);
		memcpy(C + 6, Vectors + *(INT*)(Surf + 0x14) * 12, 12);
		memcpy(C + 9, Vectors + *(INT*)(Surf + 0x0c) * 12, 12);
		BYTE Draw[0x100] = {};
		*(INT*)(Draw + 4) = r.first;
		void* Zone = (r.second >= 0 && r.second < NumZones) ? *(void**)(Model + 0x104 + r.second * 0x18) : nullptr;
		*(void**)(Draw + 0x34) = Zone ? Zone : LevelInfo;
		void* LMap = nullptr; void* FMap = nullptr;
		((FnSetupForSurf)Vt[3])(LM, Frm, C, Draw, &LMap, &FMap, 0);
		if (LMap) {
			BYTE* TI = (BYTE*)LMap;
			INT UC = *(INT*)(TI + 0x38), VC = *(INT*)(TI + 0x3c);
			BYTE* Mip = *(BYTE**)(TI + 0x50);
			DWORD* Data = *(DWORD**)Mip; INT USize = *(INT*)(Mip + 4);
			fwrite(&r.first, 4, 1, F); fwrite(&r.second, 4, 1, F); fwrite(&UC, 4, 1, F); fwrite(&VC, 4, 1, F);
			for (int v = 0; v < VC; v++) fwrite(Data + v * USize, 4, UC, F);
			Count++;
		}
		((FnThisOnly)Vt[4])(LM);
	}
	fseek(F, 4, SEEK_SET); fwrite(&Count, 4, 1, F); fclose(F);
	RenderApi.FinishMasterFrame(Render);
	LogLine(L"lmdump: %i lightmaps (TimeSeconds %.4f) -> %s", Count, Time, Path.c_str());
}

// -view=X,Y,Z,Pitch,Yaw,Roll -viewframe=F -viewshot=name [-whitetex] [-noactors]: draw one frame from that view
// with the engine's own renderer (UGameEngine::Draw order: Viewport->Lock, Render->CreateMasterFrame, DrawWorld,
// FinishMasterFrame, Viewport->Unlock(Blit) - Engine.dll!0x9f720) and capture the window. -whitetex sets every
// UPalette colour to white (Colors TArray at +0x28) and FLUSHes the render caches, so the image shows the lighting
// only (texture x lightmap with a white texture); -noactors sets bHidden on every actor for that frame.
// A sidecar <name>.txt records the view, FovAngle, client size and TimeSeconds.
static std::vector<std::pair<DWORD*, DWORD>> SavedPalette;
static void WhitenPalettes() {
	if (!SavedPalette.empty()) return;
	for (int i : FindObjectsOfClass(L"Palette")) {
		FArrayRaw* A = (FArrayRaw*)((BYTE*)ObjAt(i) + 0x28);
		DWORD* C = (DWORD*)A->Data;
		for (int k = 0; k < A->ArrayNum; k++) { SavedPalette.push_back({ C + k, C[k] }); C[k] |= 0x00ffffff; }
	}
	LogLine(L"whitetex: %i palette entries set to white", (int)SavedPalette.size());
	ViewportExec(L"FLUSH");
}
static void ViewShot(int Frame) {
	if (!RenderApi.Resolve() || !ResolveViewport()) { LogLine(L"viewshot: render API or viewport unavailable"); return; }
	if (Opt.WhiteTex) WhitenPalettes();
	void* Render = *RenderApi.GRender;
	BYTE* VA = (BYTE*)ViewportActor();
	std::vector<std::pair<DWORD*, DWORD>> SavedFlags;
	BYTE* Frm0 = (BYTE*)RenderApi.CreateMasterFrame(Render, Viewport.Obj, FVecArg{ 0, 0, 0 }, FRotArg{ 0, 0, 0 }, nullptr);
	BYTE* Level = *(BYTE**)(Frm0 + 4);
	BYTE* LevelInfo = **(BYTE***)(Level + 0x2c);
	RenderApi.FinishMasterFrame(Render);
	std::vector<std::pair<BYTE*, BYTE>> SavedDrawType;
	if (Opt.NoActors) {
		// DrawType = DT_None for every actor (meshes, sprites, movers) for this frame; bHidden (bit 1 of +0x28)
		// as well. DrawType's offset comes from the reflection walk (AActor.DrawType, a ByteProperty).
		FArrayRaw* Actors = (FArrayRaw*)(Level + 0x2c);
		INT DrawTypeOfs = -1;
		for (int i = 0; i < Actors->ArrayNum && DrawTypeOfs < 0; i++) {
			BYTE* A = ((BYTE**)Actors->Data)[i];
			if (A) if (UField* F = FindProperty((UObject*)A, L"DrawType")) DrawTypeOfs = *(INT*)((BYTE*)F + UPROPERTY_OFFSET_OFS);
		}
		for (int i = 0; i < Actors->ArrayNum; i++) {
			BYTE* A = ((BYTE**)Actors->Data)[i];
			if (!A) continue;
			DWORD* Fl = (DWORD*)(A + 0x28);
			SavedFlags.push_back({ Fl, *Fl });
			*Fl |= 2;
			if (DrawTypeOfs > 0) { SavedDrawType.push_back({ A + DrawTypeOfs, A[DrawTypeOfs] }); A[DrawTypeOfs] = 0; }
			// -nodynlights: LightType = LT_None (offset 0x1e0, Render.dll GlobalLighting) on non-static actors,
			// so only the stored (static-list) lights remain.
			if (Opt.NoDynLights && !(*Fl & 1)) { SavedDrawType.push_back({ A + 0x1e0, A[0x1e0] }); A[0x1e0] = 0; }
		}
		LogLine(L"noactors: %i actors hidden (DrawType at +0x%x)", (int)SavedFlags.size(), DrawTypeOfs);
	}
	HWND TopHw = nullptr;
	{   // bring the window to the front (the capture copies the visible screen pixels) - without activating it (owner
		// rule: no focus change); it goes back to non-topmost right after the capture
		if (Opt.ScreenCopy) EnumWindows(EnumOurWindows, (LPARAM)&TopHw);   // PrintWindow capture needs no z-order change
		if (TopHw) SetWindowPos(TopHw, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_NOACTIVATE);
		Sleep(100);
	}
	FPlaneArg FlashScale{ 0.5f, 0.5f, 0.5f, 0.f }, Zero{ 0, 0, 0, 0 };
	// Drawn three times with pauses: with page flipping / triple buffering the window shows a frame a present or two late.
	for (int Pass = 0; Pass < 3; Pass++) {
		if (RenderApi.Lock(Viewport.Obj, FlashScale, Zero, Zero, 1, nullptr, nullptr)) {
			void* Frm = RenderApi.CreateMasterFrame(Render, Viewport.Obj, FVecArg{ Opt.View[0], Opt.View[1], Opt.View[2] },
				FRotArg{ (INT)Opt.View[3], (INT)Opt.View[4], (INT)Opt.View[5] }, nullptr);
			RenderApi.DrawWorld(Render, Frm);
			RenderApi.FinishMasterFrame(Render);
			RenderApi.Unlock(Viewport.Obj, 1);
		} else LogLine(L"viewshot: Viewport->Lock failed");
		GdiFlush(); Sleep(150);
	}
	for (auto& s : SavedFlags) *s.first = s.second;
	for (auto& s : SavedDrawType) *s.first = s.second;
	std::wstring Name = Opt.ViewShotName.empty() ? Printf(L"%s_view_f%05i", Opt.Map.c_str(), Frame) : Opt.ViewShotName;
	std::wstring Png = ShotsDir + Name + L".png";
	FOverlay::EnsureParentDir(Png);
	bool ok = CaptureWindowPng(Png, Opt.ScreenCopy);
	if (TopHw) SetWindowPos(TopHw, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
	FLOAT Fov = 0;
	if (VA) if (UField* F = FindProperty((UObject*)VA, L"FovAngle")) Fov = *(FLOAT*)(VA + *(INT*)((BYTE*)F + UPROPERTY_OFFSET_OFS));
	HWND h = nullptr; EnumWindows(EnumOurWindows, (LPARAM)&h); RECT rc{}; if (h) GetClientRect(h, &rc);
	if (FILE* f = _wfopen((ShotsDir + Name + L".txt").c_str(), L"wt")) {
		fwprintf(f, L"map=%s\nview=%g,%g,%g,%d,%d,%d\nfov=%g\nclient=%dx%d\ntime=%.6f\nwhitetex=%d\nnoactors=%d\nframe=%d\n", Opt.Map.c_str(),
			Opt.View[0], Opt.View[1], Opt.View[2], (int)Opt.View[3], (int)Opt.View[4], (int)Opt.View[5], Fov, rc.right, rc.bottom,
			*(FLOAT*)(LevelInfo + 0x3b4), Opt.WhiteTex ? 1 : 0, Opt.NoActors ? 1 : 0, Frame);
		fclose(f);
	}
	LogLine(ok ? L"viewshot: saved %s (fov %g)" : L"viewshot: capture failed %s", Png.c_str(), Fov);
}

// ---------------------------------------------------------------------------------------------------------
// Main loop
// ---------------------------------------------------------------------------------------------------------
static double Seconds() { static LARGE_INTEGER f; if (!f.QuadPart) QueryPerformanceFrequency(&f); LARGE_INTEGER c; QueryPerformanceCounter(&c); return (double)c.QuadPart / f.QuadPart; }

static int RealInputDropped = 0;
static void MainLoop(UObject* Engine) {
	*Core.GIsRunning = 1;
	double OldTime = Seconds(), GameTime = 0;
	int Frame = 0;
	void* WM = Core.GWindowManager ? *Core.GWindowManager : nullptr;
	if (Opt.Seed >= 0) {
		// The engine's appRand/appFrand use the MSVC6 CRT rand() in msvcrt.dll (one per process, per-thread state).
		typedef void(__cdecl* FnSrand)(unsigned);
		FnSrand S = (FnSrand)GetProcAddress(GetModuleHandleW(L"msvcrt.dll"), "srand");
		if (S) { S((unsigned)Opt.Seed); LogLine(L"msvcrt srand(%i)", Opt.Seed); }
	}
	while (*Core.GIsRunning && !*Core.GIsRequestingExit) {
		Frame++;
		double NewTime = Seconds();
		FLOAT DeltaTime = Opt.FixedDT > 0 ? (FLOAT)Opt.FixedDT : (FLOAT)(NewTime - OldTime);
		CurFrame = Frame; CurTime = GameTime + DeltaTime;
		// Scripted input fires before the tick whose start time reaches it.
		for (auto& e : Script) {
			if (e.Done) continue;
			if (e.ByFrame ? (Frame < e.Frame) : (GameTime + 1e-9 < e.Time)) continue;
			e.Done = true;
			int K = KeyCode(e.Arg);
			if (!FrameEvents.empty()) FrameEvents += L";";
			FrameEvents += e.Action + L" " + e.Arg;
			Events.RowNamed(L"input", L"", L"", e.Action, e.Arg);
			if (!_wcsicmp(e.Action.c_str(), L"press")) { if (K >= 0) SendKey(K, IST_Press); }
			else if (!_wcsicmp(e.Action.c_str(), L"release")) { if (K >= 0) SendKey(K, IST_Release); }
			else if (!_wcsicmp(e.Action.c_str(), L"tap")) { if (K >= 0) { SendKey(K, IST_Press); PendingRelease.push_back(K); } }
			else if (!_wcsicmp(e.Action.c_str(), L"exec")) ViewportExec(e.Arg.c_str());
			else if (!_wcsicmp(e.Action.c_str(), L"shot")) TakeShot(Frame, e.Arg);   // previous frame's image
			else if (!_wcsicmp(e.Action.c_str(), L"teleport")) Teleport(e.Arg);
			else if (!_wcsicmp(e.Action.c_str(), L"trigger")) CallActors(e.Arg, L"Trigger");
			else if (!_wcsicmp(e.Action.c_str(), L"call") || !_wcsicmp(e.Action.c_str(), L"callstate")) {
				size_t sp = e.Arg.find(L' ');
				GCallInState = !_wcsicmp(e.Action.c_str(), L"callstate");
				if (sp != std::wstring::npos) CallActors(e.Arg.substr(0, sp), e.Arg.substr(sp + 1).c_str());
				GCallInState = false;
			}
			else if (!_wcsicmp(e.Action.c_str(), L"mouse")) { FLOAT dx = 0, dy = 0; swscanf(e.Arg.c_str(), L"%f %f", &dx, &dy); SendAxis(0xE4, dx); SendAxis(0xE5, dy); }
			else if (!_wcsicmp(e.Action.c_str(), L"mouseto")) {
				// (M4.2, front-end captures) absolute menu cursor: one WM_MOUSEMOVE with client coordinates sent straight
				// to the game window's procedure (bypasses the input-isolation filter of the message pump; the user's
				// real cursor is not moved). WinDrv's handler stores WindowsMouseX/Y, which HPMenu.HPConsole reads.
				int mx = 0, my = 0; swscanf(e.Arg.c_str(), L"%i %i", &mx, &my);
				HWND hw = nullptr; EnumWindows(EnumOurWindows, (LPARAM)&hw);
				if (hw) SendMessageW(hw, WM_MOUSEMOVE, 0, MAKELPARAM(mx, my));
				LogLine(L"Input: mouseto %i %i -> hwnd %p", mx, my, hw);
			}
			else if (!_wcsicmp(e.Action.c_str(), L"mousehold")) { MouseHold[0] = MouseHold[1] = 0; swscanf(e.Arg.c_str(), L"%f %f", &MouseHold[0], &MouseHold[1]); }
			else LogLine(L"Input script: unknown action %s", e.Action.c_str());
		}
		SendAxis(0xE4, MouseHold[0]); SendAxis(0xE5, MouseHold[1]);
		if (Opt.HaveCam && Frame >= Opt.CamFrame) ApplyCam();

		PatchRandImports(Opt.IsolateRand);
		if (!Opt.RealInput) RestoreHeldKeys();
		TickKeys = HeldKeysText();
		if (Frame >= Opt.TraceFrom || (Events.Enabled && Frame >= EventsFrom())) {
			if (Opt.TraceIsA || (Opt.TraceClass.empty() && Events.Enabled)) InstallEventHook(ViewportActor());
			else if (!Opt.TraceClass.empty() && Tracer.Resolve()) InstallEventHook(Tracer.Targets[0].Obj);
		}
		Tracer.SamplePre(Frame);
		Api.Tick(Engine, DeltaTime);
		if (WM && Api.SubsystemTickSlot >= 0) ((FnTick)(*(void***)WM)[Api.SubsystemTickSlot])(WM, DeltaTime);
		GameTime += DeltaTime;
		OldTime = NewTime;

		for (int K : PendingRelease) SendKey(K, IST_Release);
		PendingRelease.clear();
		Tracer.Record(Frame, GameTime, DeltaTime);
		Watcher.Tick();
		FrameEvents.clear();
		FrameCalls.clear();
		ResetRandCounts(Frame);
		if (Opt.LmDumpFrame > 0 && Frame == Opt.LmDumpFrame) DumpLightmaps(Frame);
		if (Opt.HaveView && Frame == Opt.ViewFrame) ViewShot(Frame);
		for (auto& V : Opt.Views) if (V.Frame == Frame) { memcpy(Opt.View, V.V, sizeof(Opt.View)); Opt.ViewShotName = V.Name; ViewShot(Frame); }
		for (int s : Opt.ShotFrames) if (s == Frame) TakeShot(Frame, Opt.ShotName.empty() ? L"" : (Opt.ShotFrames.size() > 1 ? Opt.ShotName + Printf(L"_f%05i", Frame) : Opt.ShotName));
		if (Opt.ExitAfterLevel >= 0 && LevelChangeFrame >= 0 && Frame >= LevelChangeFrame + Opt.ExitAfterLevel) { LogLine(L"Exit %i frames after the level change at %i", Opt.ExitAfterLevel, LevelChangeFrame); *Core.GIsRequestingExit = 1; }
		if (Opt.ExitAfter > 0 && Frame >= Opt.ExitAfter) { LogLine(L"Exit after %i frames (game time %.4f s)", Frame, GameTime); *Core.GIsRequestingExit = 1; }

		if (Opt.FixedDT <= 0 || Opt.MaxFps > 0) {
			// Engine limit (UGameEngine::GetMaxTickRate, 0 = none in single player), optionally capped by -maxfps.
			FLOAT MaxTickRate = Opt.FixedDT > 0 ? 0 : Api.GetMaxTickRate(Engine);
			if (Opt.MaxFps > 0 && (MaxTickRate <= 0 || MaxTickRate > Opt.MaxFps)) MaxTickRate = (FLOAT)Opt.MaxFps;
			if (MaxTickRate > 0) { double Delta = 1.0 / MaxTickRate - (Seconds() - OldTime); if (Delta > 0) Sleep((DWORD)(Delta * 1000)); }
		}
		MSG Msg;
		while (PeekMessageW(&Msg, nullptr, 0, 0, PM_REMOVE)) {
			if (Msg.message == WM_QUIT) *Core.GIsRequestingExit = 1;
			// Recordings take input only from the script: the user's keyboard and mouse messages never reach the
			// viewport (UWindowsViewport::ViewportWndProc turns WM_MOUSEMOVE into IK_MouseX/Y axis events,
			// WinDrv.dll!0x115e case 0x200, and WM_KEYDOWN into key presses). -realinput lets them through.
			if (!Opt.RealInput && ((Msg.message >= WM_KEYFIRST && Msg.message <= WM_KEYLAST) || (Msg.message >= WM_MOUSEFIRST && Msg.message <= WM_MOUSELAST) || Msg.message == WM_INPUT)) {
				RealInputDropped++;
				continue;
			}
			TranslateMessage(&Msg);
			DispatchMessageW(&Msg);
		}
	}
	*Core.GIsRunning = 0;
	LogLine(L"Main loop ended at frame %i (real input messages dropped: %i, scripted keys re-pressed: %i)", Frame, RealInputDropped, KeysRepressed);
}

static bool SafeReadDword(const DWORD* P, DWORD* Out) {
	__try { *Out = *P; return true; } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

// Log the module+RVA of hardware exceptions (first chance) - the engine's guard blocks then turn them into the
// "General protection fault! History: ..." message, which lacks the faulting address.
static LONG CALLBACK VectoredLogger(PEXCEPTION_POINTERS E) {
	static int Count = 0;
	DWORD Code = E->ExceptionRecord->ExceptionCode;
	if ((Code == EXCEPTION_ACCESS_VIOLATION || Code == EXCEPTION_ILLEGAL_INSTRUCTION || Code == EXCEPTION_INT_DIVIDE_BY_ZERO || Code == EXCEPTION_STACK_OVERFLOW) && Count++ < 8) {
		void* A = E->ExceptionRecord->ExceptionAddress;
		HMODULE M = nullptr; wchar_t Name[MAX_PATH] = L"?";
		if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)A, &M)) GetModuleFileNameW(M, Name, MAX_PATH);
		const wchar_t* Base = wcsrchr(Name, L'\\');
		LogLine(L"Exception 0x%08x at %s+0x%x (access %u to %p)", Code, Base ? Base + 1 : Name, (unsigned)((BYTE*)A - (BYTE*)M),
			(unsigned)(E->ExceptionRecord->NumberParameters >= 2 ? E->ExceptionRecord->ExceptionInformation[0] : 0),
			(void*)(E->ExceptionRecord->NumberParameters >= 2 ? E->ExceptionRecord->ExceptionInformation[1] : 0));
		// (M4.1) First exception only: candidate return addresses found on the stack (dwords pointing into a loaded
		// module), to locate the caller of a crash inside a shared helper such as FOutputDevice::Logf.
		if (Count == 1) {
			DWORD* Sp = (DWORD*)E->ContextRecord->Esp;
			std::wstring Line = L"  stack:";
			int Found = 0;
			for (int i = 0; i < 8192 && Found < 40; i++) {
				DWORD V = 0;
				if (!SafeReadDword(Sp + i, &V)) break;
				HMODULE M2 = nullptr; wchar_t N2[MAX_PATH];
				if (V > 0x10000 && GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)V, &M2) && GetModuleFileNameW(M2, N2, MAX_PATH)) {
					const wchar_t* B2 = wcsrchr(N2, L'\\');
					wchar_t Buf[128]; swprintf(Buf, 128, L" [%d]%s+0x%x", i, B2 ? B2 + 1 : N2, (unsigned)(V - (DWORD)(UINT_PTR)M2));
					Line += Buf; Found++;
				}
			}
			LogLine(L"%s", Line.c_str());
		}
	}
	return EXCEPTION_CONTINUE_SEARCH;
}

static int Fail(const wchar_t* Msg) {
	LogLine(L"FATAL: %s", Msg);
	GLogImpl.Close();
	HANDLE e = GetStdHandle(STD_ERROR_HANDLE);
	if (e && e != INVALID_HANDLE_VALUE) { std::string u = Wide2Utf8(std::wstring(L"reflauncher: ") + Msg + L"\r\n"); DWORD w; WriteFile(e, u.data(), (DWORD)u.size(), &w, nullptr); }
	return 2;
}

int WINAPI wWinMain(HINSTANCE hInstance, HINSTANCE, LPWSTR, int) {
	ParseOptions();
	// DPI-aware: otherwise Windows display scaling stretches the 640x480 window and a screen copy (-screencopy)
	// grabs scaled/offset pixels.
	SetProcessDPIAware();
	timeBeginPeriod(1);   // 1 ms Sleep granularity for -maxfps / GetMaxTickRate pacing
	AddVectoredExceptionHandler(1, VectoredLogger);
	// Paths: <repo>\build\reflauncher\reflauncher.exe -> repo root two levels up.
	wchar_t ExePath[1024]; GetModuleFileNameW(nullptr, ExePath, 1024);
	std::wstring Repo = FullPath(std::wstring(ExePath) + L"\\..\\..\\..\\");
	std::wstring HP1 = WithSlash(FullPath(Opt.HP1Dir.empty() ? Repo + L"HP1" : Opt.HP1Dir));
	std::wstring Out = WithSlash(FullPath(Opt.OutDir.empty() ? Repo + L"work\\ref\\hp1" : Opt.OutDir));
	Overlay.HP1Root = HP1;
	Overlay.OverlayRoot = Out + L"overlay\\";
	ShotsDir = Out + L"shots\\";
	TracesDir = Out + L"traces\\";
	std::wstring System = HP1 + L"System";
	if (!FOverlay::Exists(System + L"\\Core.dll")) return Fail((L"Core.dll not found in " + System).c_str());
	CreateDirectoryW(Out.c_str(), nullptr);
	FOverlay::EnsureParentDir(Overlay.OverlayRoot + L"System\\x");
	GLogImpl.Open(Overlay.OverlayRoot + L"System\\HP.log");
	GErrorImpl.MessageBoxOnError = Opt.MsgBox;
	LogLine(L"reflauncher (local research tool) HP1=%s overlay=%s", HP1.c_str(), Overlay.OverlayRoot.c_str());
	if (Opt.Fresh) {
		for (const wchar_t* f : { L"HP.ini", L"User.ini" }) { std::wstring p = Overlay.OverlayRoot + f; if (DeleteFileW(p.c_str())) LogLine(L"-fresh: deleted %s", p.c_str()); }
	}
	if (!Opt.InputFile.empty()) { if (!LoadScript(FullPath(Opt.InputFile))) return Fail((L"cannot read input script " + Opt.InputFile).c_str()); LogLine(L"Input script: %i events", (int)Script.size()); }
	for (wchar_t* t = wcstok(&Opt.TraceProps[0], L","); t; t = wcstok(nullptr, L",")) Tracer.Props.push_back(t);
	Tracer.ParseExtras();
	Events.Enabled = !Opt.EventsOut.empty() || !Opt.Watch.empty();
	Watcher.Parse();
	if (!Opt.ViewsFile.empty()) {
		// one view per line: <frame> <name> X Y Z Pitch Yaw Roll   (# comments)
		FILE* f = _wfopen(FullPath(Opt.ViewsFile).c_str(), L"rt");
		if (!f) return Fail((L"cannot read views file " + Opt.ViewsFile).c_str());
		wchar_t line[512];
		while (fgetws(line, 512, f)) {
			if (line[0] == L'#') continue;
			FOptions::FView V; wchar_t nm[128];
			if (swscanf(line, L"%d %127s %f %f %f %f %f %f", &V.Frame, nm, &V.V[0], &V.V[1], &V.V[2], &V.V[3], &V.V[4], &V.V[5]) == 8) { V.Name = nm; Opt.Views.push_back(V); }
		}
		fclose(f);
		LogLine(L"Views: %i", (int)Opt.Views.size());
	}

	// DLL search path and working directory = HP1\System (read-only use; all writes go through the overlay).
	SetDllDirectoryW(System.c_str());
	SetCurrentDirectoryW(System.c_str());
	HMODULE hCore = LoadLibraryW(L"Core.dll"), hEngine = LoadLibraryW(L"Engine.dll"), hWindow = LoadLibraryW(L"Window.dll"), hWinDrv = LoadLibraryW(L"WinDrv.dll");
	if (!hCore || !hEngine || !hWindow || !hWinDrv) return Fail(Printf(L"LoadLibrary failed (Core %p Engine %p Window %p WinDrv %p, error %u)", hCore, hEngine, hWindow, hWinDrv, GetLastError()).c_str());
	if (!ResolveCoreData(hCore)) return Fail(L"missing Core.dll data exports");
	Api.Init = (FnVoid)GetProcAddress(hEngine, "?Init@UGameEngine@@UAEXXZ");
	Api.Tick = (FnTick)GetProcAddress(hEngine, "?Tick@UGameEngine@@UAEXM@Z");
	Api.GetMaxTickRate = (FnFloat)GetProcAddress(hEngine, "?GetMaxTickRate@UGameEngine@@UAEMXZ");
	Api.EngineExec = (FnExec)GetProcAddress(hEngine, "?Exec@UGameEngine@@UAEHPBGAAVFOutputDevice@@@Z");
	Api.ViewportExec = (FnExec)GetProcAddress(hWinDrv, "?Exec@UWindowsViewport@@UAEHPBGAAVFOutputDevice@@@Z");
	Api.CauseInputEvent = (FnCauseInput)GetProcAddress(hWinDrv, "?CauseInputEvent@UWindowsViewport@@QAEHHW4EInputAction@@M@Z");
	Api.ExportText = (FnExportText)GetProcAddress(hCore, "?ExportText@UProperty@@UBEHHPAGPAE1H@Z");
	if (!Api.Init || !Api.Tick || !Api.GetMaxTickRate || !Api.ViewportExec || !Api.CauseInputEvent || !Api.ExportText) return Fail(L"missing engine exports");
	{
		// USubsystem::Tick slot in USubsystem's UObject vftable (Core.dll!0x7c3b8 slot 22), used for GWindowManager.
		void** vt = (void**)GetProcAddress(hCore, "??_7USubsystem@@6BUObject@@@");
		void* t = (void*)GetProcAddress(hCore, "?Tick@USubsystem@@UAEXM@Z");
		for (int i = 0; vt && t && i < 64; i++) if (vt[i] == t || Follow(vt[i]) == Follow(t)) { Api.SubsystemTickSlot = i; break; }
	}
	if (Events.Enabled) PatchSoundNatives();
	if (!PatchImport(hWinDrv, "USER32.dll", "GetKeyState", (void*)ScriptedGetKeyState)) return Fail(L"could not redirect WinDrv's GetKeyState import");
	if (!Opt.RealInput) { PatchFocusImports(hWindow, L"Window.dll"); PatchFocusImports(hWinDrv, L"WinDrv.dll"); PatchFocusImports(hEngine, L"Engine.dll"); }
	// Window.dll registers its window classes on hInstanceWindow; make sure it is set.
	if (HINSTANCE* hiw = (HINSTANCE*)GetProcAddress(hWindow, "?hInstanceWindow@@3PAUHINSTANCE__@@A")) { if (!*hiw) *hiw = hInstance; }
	if (!PresetUserDir(hCore, Overlay.OverlayRoot)) return Fail(L"could not locate appUserDir's buffer (Core.dll!0x74fab pattern)");

	// Engine command line: appInit skips the first token (program name) - Core.dll!0x54a20.. - then the first
	// remaining token, if it does not start with '-', is the startup URL (stock UGameEngine::Init).
	// Owner rule: windowed only. -WINDOW is WinDrv's own switch: UWindowsViewport::OpenWindow (WinDrv.dll!0x83e0)
	// requests the GameRenderDevice fullscreen only if StartupFullscreen && !ParseParam(cmdline,"WINDOW"), and the
	// renderer's SetRes then uses BLIT_Fullscreen|BLIT_DirectDraw (SoftDrv.dll!0x4aad2: flags = Fullscreen ? 9 : 4).
	std::wstring CmdLine = L"\"" + std::wstring(ExePath) + L"\"" + (Opt.Map.empty() ? L"" : L" " + Opt.Map) + L" -window" + Opt.Passthrough
		+ ((Opt.Sound || Opt.Passthrough.find(L"-nosound") != std::wstring::npos) ? L"" : L" -nosound"); // owner rule: silent test runs
	int ExitCode = 0;
	*Core.GIsStarted = 1;
	try {
		*Core.GIsGuarded = 1;
		appInit(GPackage, CmdLine.c_str(), &GMallocImpl, &GLogImpl, &GErrorImpl, &GWarnImpl, &GFileManagerImpl, FConfigCacheIni::Factory, 1);
		*Core.GIsServer = 1; *Core.GIsClient = 1; *Core.GIsEditor = 0; *Core.GIsScriptable = 1; *Core.GLazyLoad = 0;
		LogLine(L"appInit done; cmdline: %s", appCmdLine());

		// Configuration overrides for this run (written to the overlay HP.ini).
		FConfigCache* C = *Core.GConfig;
		if (!Opt.Renderer.empty()) {
			const wchar_t* Dev = !_wcsicmp(Opt.Renderer.c_str(), L"D3D") ? L"D3DDrv.D3DRenderDevice" : !_wcsicmp(Opt.Renderer.c_str(), L"Soft") ? L"SoftDrv.SoftwareRenderDevice" : Opt.Renderer.c_str();
			C->SetString(L"Engine.Engine", L"GameRenderDevice", Dev, nullptr);
			C->SetString(L"Engine.Engine", L"WindowedRenderDevice", Dev, nullptr);
		}
		// Owner rule: always windowed, whatever the inis say (also enforced by -window on the command line).
		C->SetBool(L"WinDrv.WindowsClient", L"StartupFullscreen", 0, nullptr);
		C->SetBool(L"D3DDrv.D3DRenderDevice", L"UseFullscreen", 0, nullptr);
		if (!Opt.RealInput) {
			// Scripted input only: no joystick polling (UWindowsViewport::UpdateInput calls joyGetPosEx when
			// UseJoystick, WinDrv.dll!0x96a0) and no mouse capture; DirectInput stays off (UseDirectInput=False).
			C->SetBool(L"WinDrv.WindowsClient", L"UseJoystick", 0, nullptr);
			C->SetBool(L"WinDrv.WindowsClient", L"CaptureMouse", 0, nullptr);
			C->SetBool(L"WinDrv.WindowsClient", L"UseDirectInput", 0, nullptr);
		}
		if (Opt.ResX > 0 && Opt.ResY > 0) {
			C->SetInt(L"WinDrv.WindowsClient", L"WindowedViewportX", Opt.ResX, nullptr);
			C->SetInt(L"WinDrv.WindowsClient", L"WindowedViewportY", Opt.ResY, nullptr);
			C->SetInt(L"WinDrv.WindowsClient", L"FullscreenViewportX", Opt.ResX, nullptr);
			C->SetInt(L"WinDrv.WindowsClient", L"FullscreenViewportY", Opt.ResY, nullptr);
		}
		if (Opt.Bits > 0) {
			C->SetInt(L"WinDrv.WindowsClient", L"WindowedColorBits", Opt.Bits, nullptr);
			C->SetInt(L"WinDrv.WindowsClient", L"FullscreenColorBits", Opt.Bits, nullptr);
		}
		for (auto& S : Opt.Sets) {
			size_t c = S.find(L':'), e = S.find(L'=', c == std::wstring::npos ? 0 : c);
			if (c == std::wstring::npos || e == std::wstring::npos) { LogLine(L"bad -set=%s (want Section:Key=Value)", S.c_str()); continue; }
			C->SetString(S.substr(0, c).c_str(), S.substr(c + 1, e - c - 1).c_str(), S.substr(e + 1).c_str(), nullptr);
			LogLine(L"-set [%s] %s=%s", S.substr(0, c).c_str(), S.substr(c + 1, e - c - 1).c_str(), S.substr(e + 1).c_str());
		}
		LogLine(L"Render device: %s; StartupFullscreen=%s", C->GetStr(L"Engine.Engine", L"GameRenderDevice", nullptr), C->GetStr(L"WinDrv.WindowsClient", L"StartupFullscreen", nullptr));

		InitWindowing();
		double T0 = Seconds();
		UClass* EngineClass = UObject::StaticLoadClass(UGameEngine::StaticClass(), nullptr, L"ini:Engine.Engine.GameEngine", nullptr, LOAD_NoFail, nullptr);
		UObject* Engine = UObject::StaticConstructObject(EngineClass, (UObject*)UObject::GetTransientPackage(), FName(NAME_None), 0, nullptr, &GErrorImpl);
		LogLine(L"Engine object: %s", Engine->GetFullName(nullptr));
		if (Opt.Seed >= 0) {
			// Seed before UGameEngine::Init as well: the startup map is loaded (and its actors' BeginPlay /
			// PlayWaiting run, drawing FRand) inside Init, after appInit has seeded the CRT from the clock. Without
			// this, Harry's initial idle animation and PlayWaiting's WaitingCount differed between runs (M2
			// stand_idle). The main loop seeds again at its start, as before.
			typedef void(__cdecl* FnSrand)(unsigned);
			if (FnSrand S = (FnSrand)GetProcAddress(GetModuleHandleW(L"msvcrt.dll"), "srand")) { S((unsigned)Opt.Seed); LogLine(L"msvcrt srand(%i) before Init", Opt.Seed); }
			PatchRandImports(Opt.IsolateRand);   // modules loaded so far (Core/Engine/Render); the rest in the main loop
		}
		Api.Init(Engine);
		LogLine(L"Engine initialized in %.3f s", Seconds() - T0);
		if (!*Core.GIsRequestingExit) MainLoop(Engine);
		Tracer.Close();
		Events.Close();
		appPreExit();
		*Core.GIsGuarded = 0;
	} catch (...) {
		Tracer.Close();
		Events.Close();
		*Core.GIsGuarded = 0;
		GErrorImpl.HandleError();
		ExitCode = 1;
	}
	// After a critical error the object system is half torn down (StaticShutdownAfterError); appExit would only
	// crash on it, so it is skipped then.
	if (!ExitCode) appExit();
	*Core.GIsStarted = 0;
	if (!Opt.RealInput) LogFocusCalls();
	LogLine(L"Exit code %i; refused writes outside overlay: %i", ExitCode, GFileManagerImpl.RefusedWrites);
	GLogImpl.Close();
	return ExitCode;
}
