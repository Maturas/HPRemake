// platform.cpp - platform objects for the HP1 engine DLLs (allocator, log, error, feedback, overlay file manager,
// file archives, ini cache). LOCAL RESEARCH TOOL ONLY (see README.md). Written from the interfaces as the DLLs
// use them; see ue1.h for the slot/layout evidence.
#include "platform.h"
#include <cstdio>
#include <cstdarg>
#include <cwchar>
#include <algorithm>

FCoreData Core;
FMallocHeap GMallocImpl;
FOutputDeviceLog GLogImpl;
FOutputDeviceErrorImpl GErrorImpl;
FFeedbackContextImpl GWarnImpl;
FFileManagerOverlay GFileManagerImpl;
FOverlay Overlay;

template<class T> static T Exp(HMODULE h, const char* Name) { return (T)GetProcAddress(h, Name); }

bool ResolveCoreData(HMODULE h) {
	Core.GMalloc = Exp<FMalloc**>(h, "?GMalloc@@3PAVFMalloc@@A");
	Core.GLog = Exp<FOutputDevice**>(h, "?GLog@@3PAVFOutputDevice@@A");
	Core.GNull = Exp<FOutputDevice**>(h, "?GNull@@3PAVFOutputDevice@@A");
	Core.GLogHook = Exp<FOutputDevice**>(h, "?GLogHook@@3PAVFOutputDevice@@A");
	Core.GConfig = Exp<FConfigCache**>(h, "?GConfig@@3PAVFConfigCache@@A");
	Core.GIsStarted = Exp<UBOOL*>(h, "?GIsStarted@@3HA");
	Core.GIsRunning = Exp<UBOOL*>(h, "?GIsRunning@@3HA");
	Core.GIsRequestingExit = Exp<UBOOL*>(h, "?GIsRequestingExit@@3HA");
	Core.GIsCriticalError = Exp<UBOOL*>(h, "?GIsCriticalError@@3HA");
	Core.GIsGuarded = Exp<UBOOL*>(h, "?GIsGuarded@@3HA");
	Core.GIsClient = Exp<UBOOL*>(h, "?GIsClient@@3HA");
	Core.GIsServer = Exp<UBOOL*>(h, "?GIsServer@@3HA");
	Core.GIsEditor = Exp<UBOOL*>(h, "?GIsEditor@@3HA");
	Core.GIsScriptable = Exp<UBOOL*>(h, "?GIsScriptable@@3HA");
	Core.GLazyLoad = Exp<UBOOL*>(h, "?GLazyLoad@@3HA");
	Core.GErrorHist = Exp<TCHAR*>(h, "?GErrorHist@@3PAGA");
	Core.GCRCTable = Exp<DWORD*>(h, "?GCRCTable@@3PAKA");
	Core.FNameNames = Exp<FArrayRaw*>(h, "?Names@FName@@0V?$TArray@PAUFNameEntry@@@@A");
	Core.GObjObjects = Exp<FArrayRaw*>(h, "?GObjObjects@UObject@@0V?$TArray@PAVUObject@@@@A");
	Core.GWindowManager = Exp<void**>(h, "?GWindowManager@@3PAVUSubsystem@@A");
	Core.StaticShutdownAfterError = Exp<void(__cdecl*)()>(h, "?StaticShutdownAfterError@UObject@@SAXXZ");
	// FArchive base vftable (Core.dll!0x7c0c8, 21 slots).
	void** vt = Exp<void**>(h, "??_7FArchive@@6B@");
	if (!vt) return false;
	for (int i = 0; i < 21; i++) Core.FArchiveBase[i] = vt[i];
	return Core.GMalloc && Core.GLog && Core.GConfig && Core.GIsRunning && Core.GErrorHist && Core.GCRCTable && Core.GObjObjects;
}

// ---------------------------------------------------------------------------------------------------------
// String helpers
// ---------------------------------------------------------------------------------------------------------
void StrFree(FStringRaw& S) { if (S.Data) GMallocImpl.Free(S.Data); S.Data = nullptr; S.ArrayNum = S.ArrayMax = 0; }
void StrAssign(FStringRaw& S, const TCHAR* V) {
	StrFree(S);
	if (V && *V) {
		INT n = (INT)wcslen(V) + 1;
		S.Data = (TCHAR*)GMallocImpl.Malloc(n * sizeof(TCHAR), L"FString");
		memcpy(S.Data, V, n * sizeof(TCHAR));
		S.ArrayNum = S.ArrayMax = n;
	}
}
std::wstring Printf(const wchar_t* Fmt, ...) {
	wchar_t buf[8192];
	va_list ap; va_start(ap, Fmt);
	int n = _vsnwprintf(buf, 8191, Fmt, ap);
	va_end(ap);
	if (n < 0) n = 8191;
	buf[n] = 0;
	return buf;
}
std::wstring Narrow2Wide(const char* s) {
	int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, nullptr, 0);
	std::wstring w(n ? n - 1 : 0, 0);
	if (n > 1) MultiByteToWideChar(CP_UTF8, 0, s, -1, &w[0], n);
	return w;
}
std::string Wide2Utf8(const std::wstring& s) {
	int n = WideCharToMultiByte(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0, nullptr, nullptr);
	std::string r(n, 0);
	if (n) WideCharToMultiByte(CP_UTF8, 0, s.c_str(), (int)s.size(), &r[0], n, nullptr, nullptr);
	return r;
}

// ---------------------------------------------------------------------------------------------------------
// FMallocHeap
// ---------------------------------------------------------------------------------------------------------
void FMallocHeap::Init() { if (!Heap) Heap = GetProcessHeap(); }
void* FMallocHeap::Malloc(DWORD Count, const TCHAR*) {
	if (!Heap) Init();
	void* p = HeapAlloc(Heap, 0, Count ? Count : 1);
	if (!p) { GLogImpl.WriteRaw(Printf(L"Critical: Ran out of memory allocating %u bytes", Count)); RaiseException(0xE0000001, 0, 0, nullptr); }
	return p;
}
void* FMallocHeap::Realloc(void* Original, DWORD Count, const TCHAR* Tag) {
	// Stock UE1 semantics: Realloc(NULL,n)=Malloc, Realloc(p,0)=Free and return NULL.
	if (!Heap) Init();
	if (!Original) return Count ? Malloc(Count, Tag) : nullptr;
	if (!Count) { HeapFree(Heap, 0, Original); return nullptr; }
	void* p = HeapReAlloc(Heap, 0, Original, Count);
	if (!p) { GLogImpl.WriteRaw(Printf(L"Critical: Ran out of memory reallocating %u bytes", Count)); RaiseException(0xE0000001, 0, 0, nullptr); }
	return p;
}
void FMallocHeap::Free(void* Original) { if (Original) HeapFree(Heap ? Heap : GetProcessHeap(), 0, Original); }
INT FMallocHeap::MemSize(void* Original) { return Original ? (INT)HeapSize(Heap, 0, Original) : 0; }
void FMallocHeap::HeapCheck() { HeapValidate(Heap, 0, nullptr); }

// ---------------------------------------------------------------------------------------------------------
// Log
// ---------------------------------------------------------------------------------------------------------
bool FOutputDeviceLog::Open(const std::wstring& Path) {
	Filename = Path;
	FOverlay::EnsureParentDir(Path);
	File = CreateFileW(Path.c_str(), GENERIC_WRITE, FILE_SHARE_READ, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
	if (File != INVALID_HANDLE_VALUE) { DWORD w; WriteFile(File, "\xEF\xBB\xBF", 3, &w, nullptr); }
	HANDLE h = GetStdHandle(STD_OUTPUT_HANDLE);
	Echo = (h && h != INVALID_HANDLE_VALUE) ? h : nullptr;
	return File != INVALID_HANDLE_VALUE;
}
void FOutputDeviceLog::WriteRaw(const std::wstring& Line) {
	std::string u = Wide2Utf8(Line + L"\r\n");
	DWORD w;
	if (File != INVALID_HANDLE_VALUE) WriteFile(File, u.data(), (DWORD)u.size(), &w, nullptr);
	if (Echo) WriteFile(Echo, u.data(), (DWORD)u.size(), &w, nullptr);
}
void FOutputDeviceLog::Serialize(const TCHAR* V, EName Event) {
	// Stock UE1 log devices drop events whose FName entry carries RF_Suppress (set by [Core.System] Suppress=).
	// FName::Names may already be gone (appExit logs "Exiting." after FName::StaticExit, Core.dll!0x55460).
	FNameEntry* E = nullptr;
	if (Core.FNameNames && (INT)Event >= 0 && (INT)Event < Core.FNameNames->ArrayNum && Core.FNameNames->Data)
		E = ((FNameEntry**)Core.FNameNames->Data)[(INT)Event];
	if (E && (E->Flags & RF_Suppress) && !(Core.GIsCriticalError && *Core.GIsCriticalError)) return;
	WriteRaw(Printf(L"%s: %s", E ? E->Name : L"Log", V ? V : L"(null)"));
}
void FOutputDeviceLog::Close() {
	if (File != INVALID_HANDLE_VALUE) { FlushFileBuffers(File); CloseHandle(File); File = INVALID_HANDLE_VALUE; }
}
void LogLine(const wchar_t* Fmt, ...) {
	wchar_t buf[4096];
	va_list ap; va_start(ap, Fmt);
	int n = _vsnwprintf(buf, 4095, Fmt, ap);
	va_end(ap);
	if (n < 0) n = 4095;
	buf[n] = 0;
	GLogImpl.WriteRaw(std::wstring(L"Launch: ") + buf);
}

// ---------------------------------------------------------------------------------------------------------
// Error device (stock UE1 FOutputDeviceWindowsError behaviour: record the message into GErrorHist, then throw
// while guarded so the DLLs' unguard blocks append the call history, else handle immediately).
// ---------------------------------------------------------------------------------------------------------
void FOutputDeviceErrorImpl::Serialize(const TCHAR* Msg, EName Event) {
	if (*Core.GIsCriticalError) {
		GLogImpl.WriteRaw(Printf(L"Critical: Error reentered: %s", Msg));
	} else {
		*Core.GIsCriticalError = 1;
		GLogImpl.WriteRaw(Printf(L"Critical: appError called: %s", Msg));
		wcsncpy(Core.GErrorHist, Msg, 4095); Core.GErrorHist[4095] = 0;
		wcsncat(Core.GErrorHist, L"\r\n\r\n", 4095 - wcslen(Core.GErrorHist));
		ErrorPos = (INT)wcslen(Core.GErrorHist);
		if (*Core.GIsGuarded) wcsncat(Core.GErrorHist, L"History: ", 4095 - wcslen(Core.GErrorHist));
		else HandleError();
	}
	if (*Core.GIsGuarded) throw 1;
	GLogImpl.Close();
	ExitProcess(3);
}
void FOutputDeviceErrorImpl::HandleError() {
	try {
		*Core.GIsGuarded = 0;
		*Core.GIsRunning = 0;
		*Core.GIsCriticalError = 1;
		if (Core.GLogHook) *Core.GLogHook = nullptr;
		GLogImpl.WriteRaw(L"Critical: === Critical error ===");
		GLogImpl.WriteRaw(std::wstring(L"Critical: ") + Core.GErrorHist);
		if (Core.StaticShutdownAfterError) Core.StaticShutdownAfterError();   // restores display mode, closes drivers
		HANDLE e = GetStdHandle(STD_ERROR_HANDLE);
		if (e && e != INVALID_HANDLE_VALUE) { std::string u = Wide2Utf8(std::wstring(L"reflauncher: critical error: ") + Core.GErrorHist + L"\r\n"); DWORD w; WriteFile(e, u.data(), (DWORD)u.size(), &w, nullptr); }
		if (MessageBoxOnError) MessageBoxW(nullptr, Core.GErrorHist, L"reflauncher: critical error", MB_OK | MB_ICONERROR);
	} catch (...) {}
	GLogImpl.Close();
	GLogImpl.File = INVALID_HANDLE_VALUE;
}

// ---------------------------------------------------------------------------------------------------------
// Feedback context: warnings/errors go to the log; prompts are answered "no" (unattended tool).
// ---------------------------------------------------------------------------------------------------------
void FFeedbackContextImpl::Serialize(const TCHAR* V, EName Event) {
	FNameEntry* E = (Core.FNameNames && (INT)Event >= 0 && (INT)Event < Core.FNameNames->ArrayNum) ? ((FNameEntry**)Core.FNameNames->Data)[(INT)Event] : nullptr;
	const TCHAR* N = E ? E->Name : L"Log";
	if (!wcscmp(N, L"Warning") || !wcscmp(N, L"ExecWarning") || !wcscmp(N, L"ScriptWarning")) WarningCount++;
	if (!wcscmp(N, L"Error") || !wcscmp(N, L"Critical")) ErrorCount++;
	if (*Core.GLog) (*Core.GLog)->Serialize(V, Event);
}
UBOOL FFeedbackContextImpl::YesNof(const TCHAR* Fmt, ...) {
	wchar_t buf[4096]; va_list ap; va_start(ap, Fmt); _vsnwprintf(buf, 4095, Fmt, ap); va_end(ap); buf[4095] = 0;
	LogLine(L"YesNo prompt answered 'No' (unattended): %s", buf);
	return 0;
}
void FFeedbackContextImpl::BeginSlowTask(const TCHAR* Task, UBOOL, UBOOL) { LogLine(L"BeginSlowTask: %s", Task ? Task : L""); }
void FFeedbackContextImpl::EndSlowTask() {}
UBOOL FFeedbackContextImpl::StatusUpdatef(INT, INT, const TCHAR*, ...) { return 1; }

// ---------------------------------------------------------------------------------------------------------
// FArchive: our declaration mirrors Core's (see ue1.h). The base slots forward to Core's own implementations
// through the exported vftable entries, so the reader/writer below only specialise the file I/O slots.
// ---------------------------------------------------------------------------------------------------------
#define BASE(i, Ret, ...) ((Ret(__thiscall*)(FArchive*, ##__VA_ARGS__))Core.FArchiveBase[i])
FArchive::FArchive() {
	// Same field values as FArchive::FArchive (Core.dll!0x6620). PACKAGE_FILE_VERSION is read through Core's
	// constructor so we never hardcode it: run it on a scratch block and copy the fields.
	struct { void* vp; INT f[11]; } tmp;
	typedef void(__thiscall* Ctor)(void*);
	static Ctor C = (Ctor)GetProcAddress(GetModuleHandleW(L"Core.dll"), "??0FArchive@@QAE@XZ");
	C(&tmp);
	memcpy(&ArVer, tmp.f, sizeof(tmp.f));
}
FArchive::~FArchive() {}
void FArchive::Serialize(void* V, INT Length) { BASE(1, void, void*, INT)(this, V, Length); }
void FArchive::SerializeBits(void* V, INT LengthBits) { BASE(2, void, void*, INT)(this, V, LengthBits); }
void FArchive::SerializeInt(DWORD& Value, DWORD Max) { BASE(3, void, DWORD&, DWORD)(this, Value, Max); }
void FArchive::Preload(UObject* Object) { BASE(4, void, UObject*)(this, Object); }
void FArchive::CountBytes(DWORD InNum, DWORD InMax) { BASE(5, void, DWORD, DWORD)(this, InNum, InMax); }
FArchive& FArchive::SerializeObjectRef(UObject*& Res) { return BASE(6, FArchive&, UObject*&)(this, Res); }
FArchive& FArchive::SerializeNameRef(FName& N) { return BASE(7, FArchive&, FName&)(this, N); }
INT FArchive::MapName(FName* Name) { return BASE(8, INT, FName*)(this, Name); }
INT FArchive::MapObject(UObject* Object) { return BASE(9, INT, UObject*)(this, Object); }
INT FArchive::Tell() { return BASE(10, INT)(this); }
INT FArchive::TotalSize() { return BASE(11, INT)(this); }
UBOOL FArchive::AtEnd() { return BASE(12, UBOOL)(this); }
void FArchive::Seek(INT InPos) { BASE(13, void, INT)(this, InPos); }
void FArchive::AttachLazyLoader(void* L) { BASE(14, void, void*)(this, L); }
void FArchive::DetachLazyLoader(void* L) { BASE(15, void, void*)(this, L); }
FArchive* FArchive::StreamAr() { return BASE(16, FArchive*)(this); }
void FArchive::Precache(INT HintCount) { BASE(17, void, INT)(this, HintCount); }
void FArchive::Flush() { BASE(18, void)(this); }
UBOOL FArchive::Close() { return BASE(19, UBOOL)(this); }
UBOOL FArchive::GetError() { return BASE(20, UBOOL)(this); }

class FArchiveFileReader : public FArchive {
public:
	HANDLE Handle; FOutputDevice* Error; INT Size, Pos, BufferBase, BufferCount;
	enum { BufSize = 65536 };
	BYTE* Buffer;
	FArchiveFileReader(HANDLE H, FOutputDevice* E, INT S) : Handle(H), Error(E), Size(S), Pos(0), BufferBase(0), BufferCount(0) {
		Buffer = new BYTE[BufSize]; ArIsLoading = ArIsPersistent = 1;
	}
	~FArchiveFileReader() override { if (Handle) Close(); delete[] Buffer; }
	bool InternalPrecache(INT PrecacheOffset, INT PrecacheSize) {
		if (Pos == PrecacheOffset && (!BufferBase || !BufferCount || BufferBase != Pos)) {
			BufferBase = Pos;
			BufferCount = (std::min)((std::min)(PrecacheSize, (INT)BufSize), Size - Pos);
			if (BufferCount < 0) BufferCount = 0;
			LARGE_INTEGER li; li.QuadPart = Pos; SetFilePointerEx(Handle, li, nullptr, FILE_BEGIN);
			DWORD got = 0;
			ReadFile(Handle, Buffer, BufferCount, &got, nullptr);
			if ((INT)got != BufferCount) {
				ArIsError = 1;
				if (Error) Error->Logf(L"ReadFile failed: Count=%i Length=%i", (INT)got, BufferCount);
				return false;
			}
		}
		return true;
	}
	void Precache(INT HintCount) override { InternalPrecache(Pos, HintCount); }
	void Seek(INT InPos) override {
		if (InPos < 0 || InPos > Size) { ArIsError = 1; if (Error) Error->Logf(L"SetFilePointer failed: %i/%i", InPos, Size); return; }
		Pos = InPos; BufferBase = Pos; BufferCount = 0;
	}
	INT Tell() override { return Pos; }
	INT TotalSize() override { return Size; }
	UBOOL Close() override { if (Handle) CloseHandle(Handle); Handle = nullptr; return !ArIsError; }
	void Serialize(void* V, INT Length) override {
		BYTE* Dst = (BYTE*)V;
		while (Length > 0) {
			INT Copy = (std::min)(Length, BufferBase + BufferCount - Pos);
			if (Copy <= 0) {
				if (Length >= BufSize) {
					LARGE_INTEGER li; li.QuadPart = Pos; SetFilePointerEx(Handle, li, nullptr, FILE_BEGIN);
					DWORD got = 0; ReadFile(Handle, Dst, Length, &got, nullptr);
					if ((INT)got != Length) { ArIsError = 1; if (Error) Error->Logf(L"ReadFile failed: Count=%i Length=%i", (INT)got, Length); }
					Pos += Length; BufferBase += Length;
					return;
				}
				InternalPrecache(Pos, INT_MAX);
				Copy = (std::min)(Length, BufferBase + BufferCount - Pos);
				if (Copy <= 0) { ArIsError = 1; if (Error) Error->Logf(L"ReadFile beyond EOF %i+%i/%i", Pos, Length, Size); }
				if (ArIsError) return;
			}
			memcpy(Dst, Buffer + Pos - BufferBase, Copy);
			Pos += Copy; Length -= Copy; Dst += Copy;
		}
	}
};

class FArchiveFileWriter : public FArchive {
public:
	HANDLE Handle; FOutputDevice* Error; INT Pos, BufferCount;
	enum { BufSize = 4096 };
	BYTE Buffer[BufSize];
	FArchiveFileWriter(HANDLE H, FOutputDevice* E, INT InPos) : Handle(H), Error(E), Pos(InPos), BufferCount(0) { ArIsSaving = ArIsPersistent = 1; }
	~FArchiveFileWriter() override { if (Handle) Close(); }
	void Seek(INT InPos) override {
		Flush();
		LARGE_INTEGER li; li.QuadPart = InPos;
		if (!SetFilePointerEx(Handle, li, nullptr, FILE_BEGIN)) { ArIsError = 1; if (Error) Error->Logf(L"SeekFailed"); }
		Pos = InPos;
	}
	INT Tell() override { return Pos; }
	UBOOL Close() override { Flush(); if (Handle) CloseHandle(Handle); Handle = nullptr; return !ArIsError; }
	void Serialize(void* V, INT Length) override {
		Pos += Length;
		BYTE* Src = (BYTE*)V;
		INT Copy;
		while (Length > (Copy = BufSize - BufferCount)) {
			memcpy(Buffer + BufferCount, Src, Copy);
			BufferCount += Copy; Length -= Copy; Src += Copy;
			Flush();
		}
		if (Length) { memcpy(Buffer + BufferCount, Src, Length); BufferCount += Length; }
	}
	void Flush() override {
		if (BufferCount && Handle) {
			DWORD w = 0;
			if (!WriteFile(Handle, Buffer, BufferCount, &w, nullptr) || (INT)w != BufferCount) { ArIsError = 1; if (Error) Error->Logf(L"WriteFailed"); }
		}
		BufferCount = 0;
	}
};

// ---------------------------------------------------------------------------------------------------------
// Overlay
// ---------------------------------------------------------------------------------------------------------
static bool StartsWithI(const std::wstring& s, const std::wstring& p) {
	return s.size() >= p.size() && _wcsnicmp(s.c_str(), p.c_str(), p.size()) == 0;
}
std::wstring FOverlay::Full(const TCHAR* Path) const {
	wchar_t buf[2048];
	DWORD n = GetFullPathNameW(Path, 2048, buf, nullptr);
	if (!n || n >= 2048) return Path;
	return buf;
}
FOverlay::EKind FOverlay::Classify(const std::wstring& F, std::wstring* Rel) const {
	if (StartsWithI(F, OverlayRoot)) { if (Rel) *Rel = F.substr(OverlayRoot.size()); return InOverlay; }
	if (StartsWithI(F, HP1Root)) { if (Rel) *Rel = F.substr(HP1Root.size()); return Inside; }
	// The roots themselves without trailing backslash.
	if (_wcsicmp(F.c_str(), OverlayRoot.substr(0, OverlayRoot.size() - 1).c_str()) == 0) { if (Rel) *Rel = L""; return InOverlay; }
	if (_wcsicmp(F.c_str(), HP1Root.substr(0, HP1Root.size() - 1).c_str()) == 0) { if (Rel) *Rel = L""; return Inside; }
	return Outside;
}
bool FOverlay::Exists(const std::wstring& P) { return GetFileAttributesW(P.c_str()) != INVALID_FILE_ATTRIBUTES; }
std::wstring FOverlay::ReadPath(const TCHAR* Path) const {
	std::wstring F = Full(Path), Rel;
	if (Classify(F, &Rel) == Inside) {
		std::wstring O = OverlayRoot + Rel;
		if (Exists(O)) return O;
	}
	return F;
}
std::wstring FOverlay::WritePath(const TCHAR* Path) const {
	std::wstring F = Full(Path), Rel;
	switch (Classify(F, &Rel)) {
	case InOverlay: return F;
	case Inside: return OverlayRoot + Rel;
	default: return L"";
	}
}
bool FOverlay::EnsureParentDir(const std::wstring& File) {
	size_t p = File.find_last_of(L"\\/");
	if (p == std::wstring::npos) return true;
	std::wstring Dir = File.substr(0, p);
	if (Exists(Dir)) return true;
	EnsureParentDir(Dir);
	return CreateDirectoryW(Dir.c_str(), nullptr) || GetLastError() == ERROR_ALREADY_EXISTS;
}

// ---------------------------------------------------------------------------------------------------------
// FFileManagerOverlay
// ---------------------------------------------------------------------------------------------------------
static void Refuse(const wchar_t* What, const TCHAR* Path) {
	GFileManagerImpl.RefusedWrites++;
	LogLine(L"Overlay: refused %s outside the overlay: %s", What, Path);
}
FArchive* FFileManagerOverlay::CreateFileReader(const TCHAR* Filename, DWORD ReadFlags, FOutputDevice* Error) {
	std::wstring P = Overlay.ReadPath(Filename);
	HANDLE h = CreateFileW(P.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
	if (h == INVALID_HANDLE_VALUE) {
		if ((ReadFlags & FILEREAD_NoFail) && Error) Error->Logf(L"Failed to read file: %s", Filename);
		return nullptr;
	}
	LARGE_INTEGER sz; GetFileSizeEx(h, &sz);
	return new FArchiveFileReader(h, Error, (INT)sz.QuadPart);
}
FArchive* FFileManagerOverlay::CreateFileWriter(const TCHAR* Filename, DWORD WriteFlags, FOutputDevice* Error) {
	std::wstring W = Overlay.WritePath(Filename);
	if (W.empty()) { Refuse(L"write", Filename); if ((WriteFlags & FILEWRITE_NoFail) && Error) Error->Logf(L"Failed to create file: %s", Filename); return nullptr; }
	FOverlay::EnsureParentDir(W);
	if ((WriteFlags & FILEWRITE_Append) && !FOverlay::Exists(W)) {
		std::wstring R = Overlay.ReadPath(Filename);   // copy-on-write from HP1
		if (R != W && FOverlay::Exists(R)) CopyFileW(R.c_str(), W.c_str(), TRUE);
	}
	if (FOverlay::Exists(W) && (WriteFlags & FILEWRITE_NoReplaceExisting)) return nullptr;
	if (WriteFlags & FILEWRITE_EvenIfReadOnly) SetFileAttributesW(W.c_str(), FILE_ATTRIBUTE_NORMAL);
	DWORD Create = (WriteFlags & FILEWRITE_Append) ? OPEN_ALWAYS : CREATE_ALWAYS;
	DWORD Share = (WriteFlags & FILEWRITE_AllowRead) ? FILE_SHARE_READ : 0;
	HANDLE h = CreateFileW(W.c_str(), GENERIC_WRITE, Share, nullptr, Create, FILE_ATTRIBUTE_NORMAL, nullptr);
	if (h == INVALID_HANDLE_VALUE) {
		if ((WriteFlags & FILEWRITE_NoFail) && Error) Error->Logf(L"Failed to create file: %s", Filename);
		return nullptr;
	}
	INT Pos = 0;
	if (WriteFlags & FILEWRITE_Append) { LARGE_INTEGER z{}, e; SetFilePointerEx(h, z, &e, FILE_END); Pos = (INT)e.QuadPart; }
	return new FArchiveFileWriter(h, Error, Pos);
}
INT FFileManagerOverlay::FileSize(const TCHAR* Filename) {
	std::wstring P = Overlay.ReadPath(Filename);
	WIN32_FILE_ATTRIBUTE_DATA d;
	if (!GetFileAttributesExW(P.c_str(), GetFileExInfoStandard, &d) || (d.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) return -1;
	return (INT)d.nFileSizeLow;
}
UBOOL FFileManagerOverlay::Delete(const TCHAR* Filename, UBOOL RequireExists, UBOOL EvenReadOnly) {
	std::wstring W = Overlay.WritePath(Filename);
	if (W.empty()) { Refuse(L"delete", Filename); return 0; }
	if (EvenReadOnly) SetFileAttributesW(W.c_str(), FILE_ATTRIBUTE_NORMAL);
	if (DeleteFileW(W.c_str())) return 1;
	std::wstring R = Overlay.ReadPath(Filename);
	if (R != W && FOverlay::Exists(R)) { LogLine(L"Overlay: not deleting read-only original %s", R.c_str()); return 0; }
	return !RequireExists && GetLastError() == ERROR_FILE_NOT_FOUND;
}
UBOOL FFileManagerOverlay::Copy(const TCHAR* Dest, const TCHAR* Src, UBOOL Replace, UBOOL EvenIfReadOnly, UBOOL, void (*)(FLOAT)) {
	std::wstring W = Overlay.WritePath(Dest);
	if (W.empty()) { Refuse(L"copy", Dest); return 0; }
	if (EvenIfReadOnly) SetFileAttributesW(W.c_str(), FILE_ATTRIBUTE_NORMAL);
	FOverlay::EnsureParentDir(W);
	return CopyFileW(Overlay.ReadPath(Src).c_str(), W.c_str(), !Replace) != 0;
}
UBOOL FFileManagerOverlay::Move(const TCHAR* Dest, const TCHAR* Src, UBOOL Replace, UBOOL EvenIfReadOnly, UBOOL Attributes) {
	std::wstring W = Overlay.WritePath(Dest);
	if (W.empty()) { Refuse(L"move", Dest); return 0; }
	std::wstring SrcW = Overlay.WritePath(Src);
	FOverlay::EnsureParentDir(W);
	if (!SrcW.empty() && FOverlay::Exists(SrcW))
		return MoveFileExW(SrcW.c_str(), W.c_str(), MOVEFILE_COPY_ALLOWED | (Replace ? MOVEFILE_REPLACE_EXISTING : 0)) != 0;
	LogLine(L"Overlay: move of read-only original %s becomes a copy", Src);
	return Copy(Dest, Src, Replace, EvenIfReadOnly, Attributes, nullptr);
}
SQWORD FFileManagerOverlay::GetGlobalTime(const TCHAR* Filename) {
	WIN32_FILE_ATTRIBUTE_DATA d;
	if (!GetFileAttributesExW(Overlay.ReadPath(Filename).c_str(), GetFileExInfoStandard, &d)) return 0;
	return ((SQWORD)d.ftLastWriteTime.dwHighDateTime << 32) | d.ftLastWriteTime.dwLowDateTime;
}
UBOOL FFileManagerOverlay::SetGlobalTime(const TCHAR* Filename) {
	std::wstring W = Overlay.WritePath(Filename);
	return !W.empty() && FOverlay::Exists(W);
}
UBOOL FFileManagerOverlay::MakeDirectory(const TCHAR* Path, UBOOL) {
	std::wstring W = Overlay.WritePath(Path);
	if (W.empty()) { Refuse(L"mkdir", Path); return 0; }
	FOverlay::EnsureParentDir(W + L"\\x");
	return FOverlay::Exists(W);
}
UBOOL FFileManagerOverlay::DeleteDirectory(const TCHAR* Path, UBOOL RequireExists, UBOOL) {
	std::wstring W = Overlay.WritePath(Path);
	if (W.empty()) { Refuse(L"rmdir", Path); return 0; }
	if (RemoveDirectoryW(W.c_str())) return 1;
	return !RequireExists;
}
FStringArrayRet FFileManagerOverlay::FindFiles(const TCHAR* Pattern, UBOOL Files, UBOOL Directories) {
	// Union of the original directory and its overlay counterpart (original order first, then overlay-only names).
	std::vector<std::wstring> Names;
	auto Scan = [&](const std::wstring& P) {
		WIN32_FIND_DATAW fd;
		HANDLE h = FindFirstFileW(P.c_str(), &fd);
		if (h == INVALID_HANDLE_VALUE) return;
		do {
			if (!wcscmp(fd.cFileName, L".") || !wcscmp(fd.cFileName, L"..")) continue;
			bool Dir = (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
			if ((Dir && !Directories) || (!Dir && !Files)) continue;
			bool Dup = false;
			for (auto& n : Names) if (!_wcsicmp(n.c_str(), fd.cFileName)) { Dup = true; break; }
			if (!Dup) Names.push_back(fd.cFileName);
		} while (FindNextFileW(h, &fd));
		FindClose(h);
	};
	std::wstring F = Overlay.Full(Pattern), Rel;
	Scan(F);
	if (Overlay.Classify(F, &Rel) == FOverlay::Inside) Scan(Overlay.OverlayRoot + Rel);
	FStringArrayRet R;
	if (!Names.empty()) {
		R.Data = (FStringRaw*)GMallocImpl.Malloc((DWORD)(Names.size() * sizeof(FStringRaw)), L"TArray");
		R.ArrayNum = R.ArrayMax = (INT)Names.size();
		for (size_t i = 0; i < Names.size(); i++) { R.Data[i] = FStringRaw{ nullptr, 0, 0 }; StrAssign(R.Data[i], Names[i].c_str()); }
	}
	return R;
}
UBOOL FFileManagerOverlay::SetDefaultDirectory(const TCHAR* Filename) { return SetCurrentDirectoryW(Filename) != 0; }
FStringRet FFileManagerOverlay::GetDefaultDirectory() {
	wchar_t buf[1024]; GetCurrentDirectoryW(1024, buf);
	FStringRaw S{ nullptr, 0, 0 }; StrAssign(S, buf);
	FStringRet R; R.Data = S.Data; R.ArrayNum = S.ArrayNum; R.ArrayMax = S.ArrayMax;
	return R;
}
bool FFileManagerOverlay::LoadText(const TCHAR* Filename, std::wstring& Out) {
	// appLoadFileToString semantics: UTF-16LE with BOM FF FE, otherwise bytes widened 1:1.
	Out.clear();
	FArchive* Ar = CreateFileReader(Filename, 0, nullptr);
	if (!Ar) return false;
	INT Size = Ar->TotalSize();
	std::vector<BYTE> b(Size + 2, 0);
	if (Size) Ar->Serialize(b.data(), Size);
	bool ok = Ar->Close() != 0;
	delete Ar;
	if (Size >= 2 && b[0] == 0xFF && b[1] == 0xFE) Out.assign((const wchar_t*)(b.data() + 2), (Size - 2) / 2);
	else { Out.resize(Size); for (INT i = 0; i < Size; i++) Out[i] = (wchar_t)b[i]; }
	return ok;
}
bool FFileManagerOverlay::SaveText(const TCHAR* Filename, const std::wstring& Text) {
	// appSaveStringToFile semantics: ANSI bytes unless a character needs more than 8 bits, then UTF-16LE + BOM.
	FArchive* Ar = CreateFileWriter(Filename, 0, nullptr);
	if (!Ar) return false;
	bool Wide = false;
	for (wchar_t c : Text) if (c > 0xff) { Wide = true; break; }
	if (Wide) { BYTE bom[2] = { 0xFF, 0xFE }; Ar->Serialize(bom, 2); Ar->Serialize((void*)Text.data(), (INT)(Text.size() * 2)); }
	else { std::string a(Text.size(), 0); for (size_t i = 0; i < Text.size(); i++) a[i] = (char)Text[i]; Ar->Serialize(&a[0], (INT)a.size()); }
	bool ok = Ar->Close() != 0;
	delete Ar;
	return ok;
}

// ---------------------------------------------------------------------------------------------------------
// TMultiMap<FString,FString> emulation, exactly as Core's inline TMapBase code builds it (see ue1.h), so the
// engine can Find/Add/Remove on the sections we hand out through GetSectionPrivate.
// ---------------------------------------------------------------------------------------------------------
static DWORD Strihash(const TCHAR* Data) {
	// appStrihash, Core.dll!0x6abc0 inlined copy.
	DWORD Hash = 0;
	while (*Data) {
		TCHAR Ch = *Data++;
		if (Ch >= 'a' && Ch <= 'z') Ch = (TCHAR)(Ch - ('a' - 'A'));
		BYTE B = (BYTE)Ch;
		Hash = ((Hash >> 8) & 0x00FFFFFF) ^ Core.GCRCTable[(Hash ^ B) & 0xFF];
		B = (BYTE)(Ch >> 8);
		Hash = ((Hash >> 8) & 0x00FFFFFF) ^ Core.GCRCTable[(Hash ^ B) & 0xFF];
	}
	return Hash;
}
static void MapRehash(FStrMultiMap& M) {
	INT* NewHash = (INT*)GMallocImpl.Malloc(M.HashCount * sizeof(INT), L"HashMapHash");
	for (INT i = 0; i < M.HashCount; i++) NewHash[i] = -1;
	for (INT i = 0; i < M.PairNum; i++) {
		FStrPair& P = M.Pairs[i];
		INT iHash = Strihash(StrPtr(P.Key)) & (M.HashCount - 1);
		P.HashNext = NewHash[iHash];
		NewHash[iHash] = i;
	}
	if (M.Hash) GMallocImpl.Free(M.Hash);
	M.Hash = NewHash;
}
static FStrMultiMap* MapNew() {
	FStrMultiMap* M = (FStrMultiMap*)GMallocImpl.Malloc(sizeof(FStrMultiMap), L"ConfigSection");
	M->Pairs = nullptr; M->PairNum = M->PairMax = 0; M->Hash = nullptr; M->HashCount = 8;
	MapRehash(*M);
	return M;
}
static FStringRaw* MapFind(FStrMultiMap& M, const TCHAR* Key) {
	if (!M.Hash || !M.HashCount) return nullptr;
	for (INT i = M.Hash[Strihash(Key) & (M.HashCount - 1)]; i != -1; i = M.Pairs[i].HashNext)
		if (!_wcsicmp(StrPtr(M.Pairs[i].Key), Key)) return &M.Pairs[i].Value;
	return nullptr;
}
static void MapAdd(FStrMultiMap& M, const TCHAR* Key, const TCHAR* Value) {
	if (M.PairNum + 1 > M.PairMax) {   // TArray::Add growth: Max = Num + 3*Num/8 + 32
		INT NewMax = M.PairNum + 1 + 3 * (M.PairNum + 1) / 8 + 32;
		M.Pairs = (FStrPair*)GMallocImpl.Realloc(M.Pairs, NewMax * sizeof(FStrPair), L"TArray");
		M.PairMax = NewMax;
	}
	FStrPair& P = M.Pairs[M.PairNum++];
	P.Key = FStringRaw{ nullptr, 0, 0 }; P.Value = FStringRaw{ nullptr, 0, 0 };
	StrAssign(P.Key, Key); StrAssign(P.Value, Value);
	INT iHash = Strihash(StrPtr(P.Key)) & (M.HashCount - 1);
	P.HashNext = M.Hash[iHash];
	M.Hash[iHash] = M.PairNum - 1;
	if (M.HashCount * 2 + 8 < M.PairNum) { M.HashCount *= 2; MapRehash(M); }
}
static void MapEmpty(FStrMultiMap& M) {
	for (INT i = 0; i < M.PairNum; i++) { StrFree(M.Pairs[i].Key); StrFree(M.Pairs[i].Value); }
	if (M.Pairs) GMallocImpl.Free(M.Pairs);
	M.Pairs = nullptr; M.PairNum = M.PairMax = 0;
	M.HashCount = 8;
	MapRehash(M);
}
static void MapDelete(FStrMultiMap* M) {
	MapEmpty(*M);
	if (M->Hash) GMallocImpl.Free(M->Hash);
	GMallocImpl.Free(M);
}

// ---------------------------------------------------------------------------------------------------------
// FConfigCacheIni (stock UE1 semantics: case-insensitive sections/keys, duplicate keys kept in file order,
// lookups return the most recently added duplicate (hash chain head), `Key="value"` quotes stripped,
// Flush writes dirty files back through the file manager (= into the overlay)).
// ---------------------------------------------------------------------------------------------------------
FStrMultiMap* FConfigCacheIni::File::FindSection(const TCHAR* Name) {
	for (auto& s : Sections) if (!_wcsicmp(s.Name.c_str(), Name)) return s.Map;
	return nullptr;
}
FStrMultiMap* FConfigCacheIni::File::AddSection(const TCHAR* Name) {
	Sections.push_back(Section{ Name, MapNew() });
	return Sections.back().Map;
}
void FConfigCacheIni::File::Free() { for (auto& s : Sections) MapDelete(s.Map); Sections.clear(); }
void FConfigCacheIni::File::Read(const TCHAR* Filename) {
	Free();
	std::wstring Text;
	if (!GFileManagerImpl.LoadText(Filename, Text)) return;
	Text.push_back(0);
	TCHAR* Ptr = &Text[0];
	FStrMultiMap* Cur = nullptr;
	bool Done = false;
	while (!Done) {
		while (*Ptr == '\r' || *Ptr == '\n') Ptr++;
		TCHAR* Start = Ptr;
		while (*Ptr && *Ptr != '\r' && *Ptr != '\n') Ptr++;
		if (*Ptr == 0) Done = true;
		*Ptr++ = 0;
		size_t L = wcslen(Start);
		if (*Start == '[' && L && Start[L - 1] == ']') {
			Start++; Start[L - 2] = 0;
			Cur = FindSection(Start);
			if (!Cur) Cur = AddSection(Start);
		} else if (Cur && *Start) {
			TCHAR* Value = wcschr(Start, '=');
			if (Value) {
				*Value++ = 0;
				size_t VL = wcslen(Value);
				if (*Value == '\"' && VL >= 2 && Value[VL - 1] == '\"') { Value++; Value[VL - 2] = 0; }
				MapAdd(*Cur, Start, Value);
			}
		}
	}
}
bool FConfigCacheIni::File::Write(const TCHAR* Filename) {
	if (!Dirty || NoSave) return true;
	Dirty = false;
	std::wstring Text;
	for (auto& s : Sections) {
		Text += L"[" + s.Name + L"]\r\n";
		for (INT i = 0; i < s.Map->PairNum; i++) {
			Text += StrPtr(s.Map->Pairs[i].Key); Text += L"="; Text += StrPtr(s.Map->Pairs[i].Value); Text += L"\r\n";
		}
		Text += L"\r\n";
	}
	return GFileManagerImpl.SaveText(Filename, Text);
}
FConfigCacheIni::File* FConfigCacheIni::Find(const TCHAR* InFilename, UBOOL CreateIfNotFound) {
	TCHAR Filename[1024];
	wcsncpy(Filename, InFilename ? InFilename : SystemIni.c_str(), 1000); Filename[1000] = 0;
	INT Len = (INT)wcslen(Filename);
	if (Len < 5 || (Filename[Len - 4] != '.' && Filename[Len - 5] != '.')) wcscat(Filename, L".ini");
	if (!_wcsicmp(Filename, L"User.ini")) wcscpy(Filename, UserIni.c_str());
	else if (!_wcsicmp(Filename, L"System.ini")) wcscpy(Filename, SystemIni.c_str());
	for (auto& f : Files) if (!_wcsicmp(f->Name.c_str(), Filename)) return f.get();
	if (CreateIfNotFound || GFileManagerImpl.FileSize(Filename) >= 0) {
		Files.push_back(std::make_unique<File>());
		File* F = Files.back().get();
		F->Name = Filename;
		F->Read(Filename);
		return F;
	}
	return nullptr;
}
UBOOL FConfigCacheIni::GetBool(const TCHAR* Section, const TCHAR* Key, UBOOL& Value, const TCHAR* Filename) {
	TCHAR Text[80];
	if (GetString(Section, Key, Text, 80, Filename)) { Value = !_wcsicmp(Text, L"True") ? 1 : (_wtoi(Text) == 1); return 1; }
	return 0;
}
UBOOL FConfigCacheIni::GetInt(const TCHAR* Section, const TCHAR* Key, INT& Value, const TCHAR* Filename) {
	TCHAR Text[80];
	if (GetString(Section, Key, Text, 80, Filename)) { Value = _wtoi(Text); return 1; }
	return 0;
}
UBOOL FConfigCacheIni::GetFloat(const TCHAR* Section, const TCHAR* Key, FLOAT& Value, const TCHAR* Filename) {
	TCHAR Text[80];
	if (GetString(Section, Key, Text, 80, Filename)) { Value = (FLOAT)_wtof(Text); return 1; }
	return 0;
}
UBOOL FConfigCacheIni::GetFString(const TCHAR* Section, const TCHAR* Key, FStringRaw& Str, const TCHAR* Filename) {
	static TCHAR Temp[4096];
	Temp[0] = 0;
	UBOOL Result = GetString(Section, Key, Temp, 4096, Filename);
	StrAssign(Str, Temp);
	return Result;
}
UBOOL FConfigCacheIni::GetString(const TCHAR* Section, const TCHAR* Key, TCHAR* Value, INT Size, const TCHAR* Filename) {
	*Value = 0;
	File* F = Find(Filename, 0);
	if (!F) return 0;
	FStrMultiMap* S = F->FindSection(Section);
	if (!S) return 0;
	FStringRaw* V = MapFind(*S, Key);
	if (!V) return 0;
	wcsncpy(Value, StrPtr(*V), Size - 1); Value[Size - 1] = 0;
	return 1;
}
const TCHAR* FConfigCacheIni::GetStr(const TCHAR* Section, const TCHAR* Key, const TCHAR* Filename) {
	static TCHAR Result[4][1024]; static INT i = 0;
	i = (i + 1) % 4;
	Result[i][0] = 0;
	GetString(Section, Key, Result[i], 1024, Filename);
	return Result[i];
}
UBOOL FConfigCacheIni::GetSection(const TCHAR* Section, TCHAR* Result, INT Size, const TCHAR* Filename) {
	*Result = 0;
	File* F = Find(Filename, 0);
	if (!F) return 0;
	FStrMultiMap* S = F->FindSection(Section);
	if (!S) return 0;
	TCHAR* End = Result;
	for (INT i = 0; i < S->PairNum; i++) {
		const TCHAR* K = StrPtr(S->Pairs[i].Key); const TCHAR* V = StrPtr(S->Pairs[i].Value);
		if (!(End - Result + (INT)wcslen(K) + (INT)wcslen(V) + 2 < Size)) break;
		End += swprintf(End, Size - (End - Result), L"%s=%s", K, V) + 1;
	}
	*End++ = 0;
	return 1;
}
FStrMultiMap* FConfigCacheIni::GetSectionPrivate(const TCHAR* Section, UBOOL Force, UBOOL Const, const TCHAR* Filename) {
	File* F = Find(Filename, Force);
	if (!F) return nullptr;
	FStrMultiMap* S = F->FindSection(Section);
	if (!S && Force) S = F->AddSection(Section);
	if (S && (Force || !Const)) F->Dirty = true;
	return S;
}
void FConfigCacheIni::EmptySection(const TCHAR* Section, const TCHAR* Filename) {
	File* F = Find(Filename, 0);
	if (!F) return;
	FStrMultiMap* S = F->FindSection(Section);
	if (S && S->PairNum) { MapEmpty(*S); F->Dirty = true; }
}
void FConfigCacheIni::SetBool(const TCHAR* Section, const TCHAR* Key, UBOOL Value, const TCHAR* Filename) { SetString(Section, Key, Value ? L"True" : L"False", Filename); }
void FConfigCacheIni::SetInt(const TCHAR* Section, const TCHAR* Key, INT Value, const TCHAR* Filename) { TCHAR T[32]; swprintf(T, 32, L"%i", Value); SetString(Section, Key, T, Filename); }
void FConfigCacheIni::SetFloat(const TCHAR* Section, const TCHAR* Key, FLOAT Value, const TCHAR* Filename) { TCHAR T[64]; swprintf(T, 64, L"%f", Value); SetString(Section, Key, T, Filename); }
void FConfigCacheIni::SetString(const TCHAR* Section, const TCHAR* Key, const TCHAR* Value, const TCHAR* Filename) {
	File* F = Find(Filename, 1);
	FStrMultiMap* S = F->FindSection(Section);
	if (!S) S = F->AddSection(Section);
	FStringRaw* Str = MapFind(*S, Key);
	if (!Str) { MapAdd(*S, Key, Value); F->Dirty = true; }
	else if (wcscmp(StrPtr(*Str), Value) != 0) { F->Dirty = true; StrAssign(*Str, Value); }
}
void FConfigCacheIni::Flush(UBOOL Read, const TCHAR* Filename) {
	for (auto& f : Files)
		if (!Filename || !_wcsicmp(f->Name.c_str(), Filename)) f->Write(f->Name.c_str());
	if (Read) {
		for (size_t i = 0; i < Files.size();) {
			if (!Filename || !_wcsicmp(Files[i]->Name.c_str(), Filename)) { Files[i]->Free(); Files.erase(Files.begin() + i); }
			else i++;
		}
	}
}
void FConfigCacheIni::Detach(const TCHAR* Filename) { File* F = Find(Filename, 1); if (F) F->NoSave = true; }
void FConfigCacheIni::Init(const TCHAR* InSystem, const TCHAR* InUser, UBOOL) { SystemIni = InSystem; UserIni = InUser; }
void FConfigCacheIni::Exit() { Flush(1, nullptr); }
void FConfigCacheIni::Dump(FOutputDevice& Ar) {
	Ar.Log(L"Files map:");
	for (auto& f : Files) Ar.Logf(L"   %s (%i sections)", f->Name.c_str(), (INT)f->Sections.size());
}
FConfigCacheIni::~FConfigCacheIni() { for (auto& f : Files) f->Free(); }
FConfigCache* FConfigCacheIni::Factory() { return new FConfigCacheIni(); }
