// platform.h - reflauncher's implementations of the platform objects the HP1 engine DLLs expect from a launcher.
// LOCAL RESEARCH TOOL ONLY (see README.md).
#pragma once
#include "ue1.h"
#include <string>
#include <vector>
#include <memory>

// Pointers to Core.dll data exports, resolved with GetProcAddress after Core.dll is loaded (data cannot be
// delay-load imported).
struct FCoreData {
	FMalloc** GMalloc;
	FOutputDevice** GLog;
	FOutputDevice** GNull;
	FOutputDevice** GLogHook;
	FConfigCache** GConfig;
	UBOOL* GIsStarted; UBOOL* GIsRunning; UBOOL* GIsRequestingExit; UBOOL* GIsCriticalError; UBOOL* GIsGuarded;
	UBOOL* GIsClient; UBOOL* GIsServer; UBOOL* GIsEditor; UBOOL* GIsScriptable; UBOOL* GLazyLoad;
	TCHAR* GErrorHist;             // TCHAR[4096]
	DWORD* GCRCTable;              // DWORD[256], filled by appInit (Core.dll!0x54980 first loop, poly 0x04C11DB7)
	FArrayRaw* FNameNames;         // TArray<FNameEntry*> FName::Names
	FArrayRaw* GObjObjects;        // TArray<UObject*> UObject::GObjObjects
	void** GWindowManager;         // USubsystem* (Core export), created by InitWindowing
	void (__cdecl* StaticShutdownAfterError)();
	// Core's FArchive base implementations, used for the FArchive slots our archives do not specialise.
	void* FArchiveBase[21];
};
extern FCoreData Core;
bool ResolveCoreData(HMODULE hCore);

// String helpers over GMalloc-owned FStrings.
void StrAssign(FStringRaw& S, const TCHAR* V);
void StrFree(FStringRaw& S);
inline const TCHAR* StrPtr(const FStringRaw& S) { return S.ArrayNum ? S.Data : L""; }
std::wstring Printf(const wchar_t* Fmt, ...);
std::wstring Narrow2Wide(const char* s);
std::string Wide2Utf8(const std::wstring& s);

// ---- FMalloc on the process heap (HeapAlloc returns 8-byte aligned blocks on x86, as UE1 requires).
class FMallocHeap : public FMalloc {
public:
	const TCHAR* Tag = nullptr;
	HANDLE Heap = nullptr;
	void* Malloc(DWORD Count, const TCHAR* Tag) override;
	void* Realloc(void* Original, DWORD Count, const TCHAR* Tag) override;
	void Free(void* Original) override;
	INT MemSize(void* Original) override;
	void SetTag(const TCHAR* InTag) override { Tag = InTag; }
	const TCHAR* GetTag() override { return Tag; }
	void DumpAllocs() override {}
	void HeapCheck() override;
	void Init() override;
	void Exit() override {}
};

// ---- Log file + optional stdout echo.
class FOutputDeviceLog : public FOutputDevice {
public:
	HANDLE File = INVALID_HANDLE_VALUE;
	HANDLE Echo = nullptr;
	std::wstring Filename;
	bool Open(const std::wstring& Path);
	void Serialize(const TCHAR* V, EName Event) override;
	void WriteRaw(const std::wstring& Line);
	void Close();
};

class FOutputDeviceErrorImpl : public FOutputDeviceError {
public:
	INT ErrorPos = 0;
	bool MessageBoxOnError = false;
	void Serialize(const TCHAR* V, EName Event) override;
	void HandleError() override;
};

class FFeedbackContextImpl : public FFeedbackContext {
public:
	INT WarningCount = 0, ErrorCount = 0;
	void Serialize(const TCHAR* V, EName Event) override;
	UBOOL YesNof(const TCHAR* Fmt, ...) override;
	void BeginSlowTask(const TCHAR* Task, UBOOL StatusWindow, UBOOL Cancelable) override;
	void EndSlowTask() override;
	UBOOL StatusUpdatef(INT Numerator, INT Denominator, const TCHAR* Fmt, ...) override;
	void SetContext(void* InSupplier) override {}
};

// ---- Overlay file system: reads fall back from <Overlay>\rel to <HP1>\rel, writes always go to the overlay.
struct FOverlay {
	std::wstring HP1Root;      // e.g. <repo>\HP1\  (trailing backslash)
	std::wstring OverlayRoot;  // e.g. <repo>\work\ref\hp1\overlay\  (trailing backslash)
	enum EKind { Inside, InOverlay, Outside };
	std::wstring Full(const TCHAR* Path) const;
	EKind Classify(const std::wstring& Full, std::wstring* Rel) const;
	std::wstring ReadPath(const TCHAR* Path) const;   // existing file to read (overlay first)
	std::wstring WritePath(const TCHAR* Path) const;  // overlay file to write; empty = refused
	static bool EnsureParentDir(const std::wstring& File);
	static bool Exists(const std::wstring& P);
};
extern FOverlay Overlay;

class FFileManagerOverlay : public FFileManager {
public:
	FArchive* CreateFileReader(const TCHAR* Filename, DWORD ReadFlags, FOutputDevice* Error) override;
	FArchive* CreateFileWriter(const TCHAR* Filename, DWORD WriteFlags, FOutputDevice* Error) override;
	INT FileSize(const TCHAR* Filename) override;
	UBOOL Delete(const TCHAR* Filename, UBOOL RequireExists, UBOOL EvenReadOnly) override;
	UBOOL Copy(const TCHAR* Dest, const TCHAR* Src, UBOOL Replace, UBOOL EvenIfReadOnly, UBOOL Attributes, void (*Progress)(FLOAT)) override;
	UBOOL Move(const TCHAR* Dest, const TCHAR* Src, UBOOL Replace, UBOOL EvenIfReadOnly, UBOOL Attributes) override;
	SQWORD GetGlobalTime(const TCHAR* Filename) override;
	UBOOL SetGlobalTime(const TCHAR* Filename) override;
	UBOOL MakeDirectory(const TCHAR* Path, UBOOL Tree) override;
	UBOOL DeleteDirectory(const TCHAR* Path, UBOOL RequireExists, UBOOL Tree) override;
	FStringArrayRet FindFiles(const TCHAR* Filename, UBOOL Files, UBOOL Directories) override;
	UBOOL SetDefaultDirectory(const TCHAR* Filename) override;
	FStringRet GetDefaultDirectory() override;
	void Init(UBOOL Startup) override {}
	// helpers
	bool LoadText(const TCHAR* Filename, std::wstring& Out);
	bool SaveText(const TCHAR* Filename, const std::wstring& Text);
	INT RefusedWrites = 0;
};

// ---- Ini cache with stock UE1 FConfigCacheIni semantics.
class FConfigCacheIni : public FConfigCache {
public:
	struct Section { std::wstring Name; FStrMultiMap* Map; };
	struct File { std::wstring Name; std::vector<Section> Sections; bool Dirty = false, NoSave = false;
		FStrMultiMap* FindSection(const TCHAR* Name); FStrMultiMap* AddSection(const TCHAR* Name);
		void Read(const TCHAR* Filename); bool Write(const TCHAR* Filename); void Free(); };
	std::vector<std::unique_ptr<File>> Files;
	std::wstring SystemIni, UserIni;

	File* Find(const TCHAR* InFilename, UBOOL CreateIfNotFound);

	UBOOL GetBool(const TCHAR* Section, const TCHAR* Key, UBOOL& Value, const TCHAR* Filename) override;
	UBOOL GetInt(const TCHAR* Section, const TCHAR* Key, INT& Value, const TCHAR* Filename) override;
	UBOOL GetFloat(const TCHAR* Section, const TCHAR* Key, FLOAT& Value, const TCHAR* Filename) override;
	UBOOL GetFString(const TCHAR* Section, const TCHAR* Key, FStringRaw& Str, const TCHAR* Filename) override;
	UBOOL GetString(const TCHAR* Section, const TCHAR* Key, TCHAR* Value, INT Size, const TCHAR* Filename) override;
	const TCHAR* GetStr(const TCHAR* Section, const TCHAR* Key, const TCHAR* Filename) override;
	UBOOL GetSection(const TCHAR* Section, TCHAR* Value, INT Size, const TCHAR* Filename) override;
	FStrMultiMap* GetSectionPrivate(const TCHAR* Section, UBOOL Force, UBOOL Const, const TCHAR* Filename) override;
	void EmptySection(const TCHAR* Section, const TCHAR* Filename) override;
	void SetBool(const TCHAR* Section, const TCHAR* Key, UBOOL Value, const TCHAR* Filename) override;
	void SetInt(const TCHAR* Section, const TCHAR* Key, INT Value, const TCHAR* Filename) override;
	void SetFloat(const TCHAR* Section, const TCHAR* Key, FLOAT Value, const TCHAR* Filename) override;
	void SetString(const TCHAR* Section, const TCHAR* Key, const TCHAR* Value, const TCHAR* Filename) override;
	void Flush(UBOOL Read, const TCHAR* Filename) override;
	void Detach(const TCHAR* Filename) override;
	void Init(const TCHAR* InSystem, const TCHAR* InUser, UBOOL RequireConfig) override;
	void Exit() override;
	void Dump(FOutputDevice& Ar) override;
	~FConfigCacheIni() override;
	static FConfigCache* Factory();
};

extern FMallocHeap GMallocImpl;
extern FOutputDeviceLog GLogImpl;
extern FOutputDeviceErrorImpl GErrorImpl;
extern FFeedbackContextImpl GWarnImpl;
extern FFileManagerOverlay GFileManagerImpl;
void LogLine(const wchar_t* Fmt, ...);   // writes "Launch: ..." to the log
