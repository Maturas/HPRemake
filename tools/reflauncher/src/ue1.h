// ue1.h - minimal declarations of the HP1 (UE1 v76, KnowWonder, Oct 2001) engine interfaces used by reflauncher.
//
// LOCAL RESEARCH TOOL ONLY - never part of any build or distribution of the remake. Contains no original code.
//
// Everything here is written from the DLLs' export tables and the Ghidra decompiles in work\hp1\decomp\.
// Layouts that the DLLs depend on cite their evidence as `Module.dll!0xRVA function` (RVA = image-relative).
// The engine is a UNICODE build: TCHAR is a 16-bit unsigned short (`G` / `PBG` in the mangled names), so this
// project is compiled with /Zc:wchar_t- (wchar_t == unsigned short) and UNICODE.
//
// Virtual interfaces that the *DLLs call into* (FMalloc, FOutputDevice, FOutputDeviceError, FFeedbackContext,
// FFileManager, FArchive, FConfigCache) are declared here with methods in exact vtable-slot order. Overloaded
// names are deliberately avoided (MSVC groups and reverses overloaded virtuals), so slot N is the N-th virtual
// declared. Slot orders were established with tools\reflauncher\inspect\vtables.py (exported ??_7 vftables) and
// tools\reflauncher\inspect\callsites.py (pushed argument counts at the DLLs' call sites).
#pragma once
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#ifdef _NATIVE_WCHAR_T_DEFINED
#error "Build with /Zc:wchar_t- : the engine's TCHAR is unsigned short (mangled 'G')."
#endif

typedef int INT;
typedef int UBOOL;            // appInit's last parameter mangles as 'H' (int)
typedef float FLOAT;
typedef __int64 SQWORD;       // FFileManager::GetGlobalTime returns SQWORD

#define CORE_IMPORT __declspec(dllimport)

class UObject;
class UClass;
class UField;
class UProperty;
class UPackageMap;
class UPackage;

// ---------------------------------------------------------------------------------------------------------
// Names
// ---------------------------------------------------------------------------------------------------------
enum EName { NAME_None = 0 };
enum EFindName { FNAME_Find = 0, FNAME_Add = 1 };

// FNameEntry: {INT Index; DWORD Flags; FNameEntry* HashNext; TCHAR Name[64]}. The log device checks
// RF_Suppress (0x1000) in Flags, as USystem's `Suppress=` list sets it (stock UE1 behaviour).
struct FNameEntry { INT Index; DWORD Flags; FNameEntry* HashNext; TCHAR Name[64]; };
#define RF_Suppress 0x00001000

class FName {
public:
	INT Index;
	FName() : Index(0) {}
	FName(EName N) : Index((INT)N) {}
	CORE_IMPORT FName(const TCHAR* Name, EFindName FindType);   // ??0FName@@QAE@PBGW4EFindName@@@Z
	CORE_IMPORT const TCHAR* operator*() const;                // ??DFName@@QBEPBGXZ
	CORE_IMPORT static const TCHAR* SafeString(EName Index);   // ?SafeString@FName@@SAPBGW4EName@@@Z
	CORE_IMPORT static FNameEntry* GetEntry(INT i);             // ?GetEntry@FName@@SAPAUFNameEntry@@H@Z
};

// ---------------------------------------------------------------------------------------------------------
// Containers. TArray = {Data, ArrayNum, ArrayMax} (Core.dll!0xaeb0 reads Num at +4; Core.dll!0x6f60 FString
// realloc). FString = TArray<TCHAR> whose ArrayNum includes the terminating 0 (0 = empty, Data may be NULL).
// Memory is always owned by GMalloc (= our FMallocHeap), so the engine can free what we allocate and vice versa.
// ---------------------------------------------------------------------------------------------------------
struct FArrayRaw { void* Data; INT ArrayNum; INT ArrayMax; };

// TMapBase<TK,TI> = {TArray<TPair> Pairs; INT* Hash; INT HashCount;} - Core.dll!0xaeb0 (Rehash: HashCount at
// +0x10, Hash at +0x0c, `GMalloc->Malloc(HashCount*4, "HashMapHash")`, buckets filled with INDEX_NONE).
// TPair<FString,FString> = {INT HashNext; FString Key; FString Value;} (28 bytes; Core.dll!0x6a490 walks
// 7-dword pairs). Key hash = appStrihash (Core.dll!0x6abc0: CRC over the upper-cased UTF-16 code units, low byte
// then high byte, through GCRCTable; ASCII-only upper-casing).
struct FStringRaw { TCHAR* Data; INT ArrayNum; INT ArrayMax; };
struct FStrPair { INT HashNext; FStringRaw Key; FStringRaw Value; };
struct FStrMultiMap { FStrPair* Pairs; INT PairNum; INT PairMax; INT* Hash; INT HashCount; };

// Return-by-value types (FFileManager::FindFiles / GetDefaultDirectory). They have user-declared ctors/dtors so
// MSVC returns them through a hidden pointer, as the MSVC6-built callers expect (Core.dll!0x5447a pushes the
// result address as the first stack argument of FindFiles). Ownership passes to the caller (the engine), which
// frees with GMalloc; therefore these destructors are intentionally empty.
struct FStringRet { TCHAR* Data; INT ArrayNum; INT ArrayMax; FStringRet() : Data(0), ArrayNum(0), ArrayMax(0) {} ~FStringRet() {} };
struct FStringArrayRet { FStringRaw* Data; INT ArrayNum; INT ArrayMax; FStringArrayRet() : Data(0), ArrayNum(0), ArrayMax(0) {} ~FStringArrayRet() {} };

// ---------------------------------------------------------------------------------------------------------
// FOutputDevice family. Exported vftables (Core.dll): FOutputDevice 1 slot @0x7c000, FOutputDeviceError 2 slots
// @0x7c004, FFeedbackContext 6 slots @0x7c058, all _purecall. Constructors only store the vptr (Core.dll!0x5e70,
// 0x6130), i.e. no data members.
// ---------------------------------------------------------------------------------------------------------
class FOutputDevice {
public:
	virtual void Serialize(const TCHAR* V, EName Event) = 0;          // slot 0
	CORE_IMPORT void Log(const TCHAR* S);                             // ?Log@FOutputDevice@@QAEXPBG@Z
	CORE_IMPORT void __cdecl Logf(const TCHAR* Fmt, ...);             // ?Logf@FOutputDevice@@QAAXPBGZZ
};

class FOutputDeviceError : public FOutputDevice {
public:
	virtual void HandleError() = 0;                                   // slot 1
};

// Slot order = stock UE1 (YesNof, BeginSlowTask, EndSlowTask, StatusUpdatef, SetContext) confirmed by call sites:
// Engine.dll!0x103337 UGameEngine::SaveGame calls +8 with 3 args (Task,1,0) and +0xc with none;
// Engine.dll!0xc8130 calls +0x10 cdecl with (this, Num, Den, L"%s", text); Core ExportToFile calls +4 cdecl.
class FFeedbackContext : public FOutputDevice {
public:
	virtual UBOOL YesNof(const TCHAR* Fmt, ...) = 0;                  // slot 1 (cdecl, this on stack)
	virtual void BeginSlowTask(const TCHAR* Task, UBOOL StatusWindow, UBOOL Cancelable) = 0; // slot 2
	virtual void EndSlowTask() = 0;                                   // slot 3
	virtual UBOOL StatusUpdatef(INT Numerator, INT Denominator, const TCHAR* Fmt, ...) = 0; // slot 4 (cdecl)
	virtual void SetContext(void* InSupplier) = 0;                    // slot 5
};

// ---------------------------------------------------------------------------------------------------------
// FMalloc - exported vftable Core.dll!0x7c010, 10 slots: 0-2 pure, 3 MemSize (base: return 0, Core.dll!0x5f30),
// 4 SetTag (base: no-op, 0x5f50), 5 GetTag (base: return 0, 0x5f70), 6-9 pure. KnowWonder added the 3 tag/size
// slots to the stock 7-slot interface. Evidence: appInit calls +0x20 (Init) right after storing GMalloc
// (Core.dll!0x54980); appExit calls +0x18 (DumpAllocs) when !GIsCriticalError (Core.dll!0x55460); FString
// growth calls +0x10 with L"FString" (SetTag) around a Realloc (Core.dll!0x6f87); Malloc(+0) gets (Count, L"new");
// Free is +8 (appInit frees FString data through it).
// ---------------------------------------------------------------------------------------------------------
class FMalloc {
public:
	virtual void* Malloc(DWORD Count, const TCHAR* Tag) = 0;               // 0
	virtual void* Realloc(void* Original, DWORD Count, const TCHAR* Tag) = 0; // 1
	virtual void Free(void* Original) = 0;                                 // 2
	virtual INT MemSize(void* Original) = 0;                               // 3
	virtual void SetTag(const TCHAR* Tag) = 0;                             // 4
	virtual const TCHAR* GetTag() = 0;                                     // 5
	virtual void DumpAllocs() = 0;                                         // 6
	virtual void HeapCheck() = 0;                                          // 7
	virtual void Init() = 0;                                               // 8
	virtual void Exit() = 0;                                               // 9
};

// ---------------------------------------------------------------------------------------------------------
// FArchive - exported vftable Core.dll!0x7c0c8, 21 slots (vtables.py):
//  0 scalar deleting dtor, 1 Serialize, 2 SerializeBits, 3 SerializeInt, 4 Preload, 5 CountBytes,
//  6 operator<<(UObject*&), 7 operator<<(FName&), 8 MapName, 9 MapObject, 10 Tell, 11 TotalSize, 12 AtEnd,
//  13 Seek, 14 AttachLazyLoader, 15 DetachLazyLoader, 16 StreamAr (KnowWonder/v76 addition), 17 Precache,
//  18 Flush, 19 Close, 20 GetError.
// Data (FArchive::FArchive, Core.dll!0x6620; 0x30 bytes): +4 ArVer=PACKAGE_FILE_VERSION, +8 ArNetVer=400,
//  +0xc ArLicenseeVer, +0x10 ArIsLoading, +0x14 ArIsSaving, +0x18 ArIsTrans, +0x1c ArIsPersistent,
//  +0x20 ArForEdit=1, +0x24 ArForClient=1, +0x28 ArForServer=1, +0x2c ArIsError (Close returns !ArIsError,
//  Core.dll!0x65b0; NetVer masks +8, Core.dll!0x6690).
// Our file archives derive from this declaration; slots we do not specialise forward to Core's exported base
// implementations (see platform.cpp), so behaviour matches the engine exactly.
// ---------------------------------------------------------------------------------------------------------
class FArchive {
public:
	virtual ~FArchive();                                                    // 0
	virtual void Serialize(void* V, INT Length);                            // 1
	virtual void SerializeBits(void* V, INT LengthBits);                    // 2
	virtual void SerializeInt(DWORD& Value, DWORD Max);                     // 3
	virtual void Preload(UObject* Object);                                  // 4
	virtual void CountBytes(DWORD InNum, DWORD InMax);                      // 5
	virtual FArchive& SerializeObjectRef(UObject*& Res);                    // 6 operator<<(UObject*&)
	virtual FArchive& SerializeNameRef(FName& N);                           // 7 operator<<(FName&)
	virtual INT MapName(FName* Name);                                       // 8
	virtual INT MapObject(UObject* Object);                                 // 9
	virtual INT Tell();                                                     // 10
	virtual INT TotalSize();                                                // 11
	virtual UBOOL AtEnd();                                                  // 12
	virtual void Seek(INT InPos);                                           // 13
	virtual void AttachLazyLoader(void* LazyLoader);                        // 14
	virtual void DetachLazyLoader(void* LazyLoader);                        // 15
	virtual FArchive* StreamAr();                                           // 16
	virtual void Precache(INT HintCount);                                   // 17
	virtual void Flush();                                                   // 18
	virtual UBOOL Close();                                                  // 19
	virtual UBOOL GetError();                                               // 20

	INT ArVer, ArNetVer, ArLicenseeVer;
	UBOOL ArIsLoading, ArIsSaving, ArIsTrans, ArIsPersistent, ArForEdit, ArForClient, ArForServer, ArIsError;
	FArchive();
};
static_assert(sizeof(FArchive) == 0x30, "FArchive layout (Core.dll!0x6620)");

// ---------------------------------------------------------------------------------------------------------
// FFileManager - exported vftable Core.dll!0x7c084, 14 slots: 0-12 pure, 13 Init(UBOOL) (base no-op 0x61f0).
// Order = stock UE1, confirmed by argument counts at call sites (callsites.py): +0 CreateFileReader(3),
// +0xc Delete(3), +0x10 Copy(6, Engine.dll!0x9ade2), +0x14 Move(5), +0x20 MakeDirectory(2, L"..\\Logs"),
// +0x28 FindFiles(hidden result + 3), +0x2c SetDefaultDirectory(1, appInit passes appBaseDir()),
// +0x30 GetDefaultDirectory(hidden result), +0x34 Init(1) from appInit, +8 FileSize(1) used by appInit.
// ---------------------------------------------------------------------------------------------------------
class FFileManager {
public:
	virtual FArchive* CreateFileReader(const TCHAR* Filename, DWORD ReadFlags, FOutputDevice* Error) = 0;   // 0
	virtual FArchive* CreateFileWriter(const TCHAR* Filename, DWORD WriteFlags, FOutputDevice* Error) = 0;  // 1
	virtual INT FileSize(const TCHAR* Filename) = 0;                                                        // 2
	virtual UBOOL Delete(const TCHAR* Filename, UBOOL RequireExists, UBOOL EvenReadOnly) = 0;               // 3
	virtual UBOOL Copy(const TCHAR* Dest, const TCHAR* Src, UBOOL Replace, UBOOL EvenIfReadOnly, UBOOL Attributes, void (*Progress)(FLOAT)) = 0; // 4
	virtual UBOOL Move(const TCHAR* Dest, const TCHAR* Src, UBOOL Replace, UBOOL EvenIfReadOnly, UBOOL Attributes) = 0; // 5
	virtual SQWORD GetGlobalTime(const TCHAR* Filename) = 0;                                                // 6
	virtual UBOOL SetGlobalTime(const TCHAR* Filename) = 0;                                                 // 7
	virtual UBOOL MakeDirectory(const TCHAR* Path, UBOOL Tree) = 0;                                         // 8
	virtual UBOOL DeleteDirectory(const TCHAR* Path, UBOOL RequireExists, UBOOL Tree) = 0;                  // 9
	virtual FStringArrayRet FindFiles(const TCHAR* Filename, UBOOL Files, UBOOL Directories) = 0;           // 10
	virtual UBOOL SetDefaultDirectory(const TCHAR* Filename) = 0;                                           // 11
	virtual FStringRet GetDefaultDirectory() = 0;                                                           // 12
	virtual void Init(UBOOL Startup) = 0;                                                                   // 13
};
#define FILEREAD_NoFail 0x01
#define FILEWRITE_NoFail 0x01
#define FILEWRITE_NoReplaceExisting 0x02
#define FILEWRITE_EvenIfReadOnly 0x04
#define FILEWRITE_Unbuffered 0x08
#define FILEWRITE_Append 0x10
#define FILEWRITE_AllowRead 0x20

// ---------------------------------------------------------------------------------------------------------
// FConfigCache - no vftable is exported (stock UE1 implements it in the launcher). 19 slots, established from
// call sites in Core/Engine/Window/Editor/IpDrv (callsites.py, args listed first..last):
//  +0x00 GetBool(Sec,Key,UBOOL&,File)       Editor.dll!0x26834 (L"Flags", L"AllowDownload", &v, file)
//  +0x0c GetString(Sec,Key,FString&,File)   Engine.dll!0x9a43a (L"Link", L"Server", &str, file)
//  +0x10 GetString(Sec,Key,TCHAR*,Size,File) appInit Core.dll!0x54e2d (L"Engine.Engine", L"Language", buf, 0x100, 0)
//  +0x14 GetStr(Sec,Key,File)               Engine.dll!0x12ceb1 (L"URL", L"ProtocolDescription", 0)
//  +0x18 GetSection(Sec,TCHAR*,Size,File)   Core.dll!0x62b90 (L"Public", buf, 0x7fff, file) UObject::CacheDrivers
//  +0x1c GetSectionPrivate(Sec,Force,Const,File) Core.dll!0x5a9ad (sec, 0, 1, file) UObject::LoadConfig
//  +0x28 SetInt                             Window.dll!0x2e796 (L"WindowPositions", key, v, file)
//  +0x30 SetString(Sec,Key,Value,File)      appInit Core.dll!0x54e6a / 0x55221
//  +0x34 Flush(Read,File)                   appInit Core.dll!0x55379 (0,0); USystem::Exec
//  +0x38 Detach(File)                       Editor.dll!0x293eb
//  +0x3c Init(System,User,RequireConfig)    appInit Core.dll!0x54df2 (Ini, UserIni, RequireConfig) and again on a
//                                           second instance with (L"default.ini", UserIni, RequireConfig) whose
//                                           Language value is copied into GConfig (Core.dll!0x54e0a..0x54e6a)
//  +0x40 Exit()                             appExit Core.dll!0x554b1
//  +0x44 Dump(FOutputDevice&)               USystem::Exec Core.dll!0x7325c
//  +0x48 scalar deleting dtor(1)            appExit Core.dll!0x554c2 (`delete GConfig`)
// The 8 slots not observed with arguments (GetInt, GetFloat, EmptySection, SetBool, SetFloat) fall in the stock
// UE1 order between the observed ones; the stock order is consistent with every observed offset.
// ---------------------------------------------------------------------------------------------------------
class FConfigCache {
public:
	virtual UBOOL GetBool(const TCHAR* Section, const TCHAR* Key, UBOOL& Value, const TCHAR* Filename) = 0;      // 0
	virtual UBOOL GetInt(const TCHAR* Section, const TCHAR* Key, INT& Value, const TCHAR* Filename) = 0;         // 1
	virtual UBOOL GetFloat(const TCHAR* Section, const TCHAR* Key, FLOAT& Value, const TCHAR* Filename) = 0;     // 2
	virtual UBOOL GetFString(const TCHAR* Section, const TCHAR* Key, FStringRaw& Str, const TCHAR* Filename) = 0; // 3
	virtual UBOOL GetString(const TCHAR* Section, const TCHAR* Key, TCHAR* Value, INT Size, const TCHAR* Filename) = 0; // 4
	virtual const TCHAR* GetStr(const TCHAR* Section, const TCHAR* Key, const TCHAR* Filename) = 0;              // 5
	virtual UBOOL GetSection(const TCHAR* Section, TCHAR* Value, INT Size, const TCHAR* Filename) = 0;           // 6
	virtual FStrMultiMap* GetSectionPrivate(const TCHAR* Section, UBOOL Force, UBOOL Const, const TCHAR* Filename) = 0; // 7
	virtual void EmptySection(const TCHAR* Section, const TCHAR* Filename) = 0;                                  // 8
	virtual void SetBool(const TCHAR* Section, const TCHAR* Key, UBOOL Value, const TCHAR* Filename) = 0;       // 9
	virtual void SetInt(const TCHAR* Section, const TCHAR* Key, INT Value, const TCHAR* Filename) = 0;          // 10
	virtual void SetFloat(const TCHAR* Section, const TCHAR* Key, FLOAT Value, const TCHAR* Filename) = 0;      // 11
	virtual void SetString(const TCHAR* Section, const TCHAR* Key, const TCHAR* Value, const TCHAR* Filename) = 0; // 12
	virtual void Flush(UBOOL Read, const TCHAR* Filename) = 0;                                                   // 13
	virtual void Detach(const TCHAR* Filename) = 0;                                                              // 14
	virtual void Init(const TCHAR* InSystem, const TCHAR* InUser, UBOOL RequireConfig) = 0;                      // 15
	virtual void Exit() = 0;                                                                                     // 16
	virtual void Dump(FOutputDevice& Ar) = 0;                                                                    // 17
	virtual ~FConfigCache() {}                                                                                   // 18
};

// ---------------------------------------------------------------------------------------------------------
// Core.dll functions (imported through the generated Core.lib, delay-loaded).
// ---------------------------------------------------------------------------------------------------------
// ?appInit@@YAXPBG0PAVFMalloc@@PAVFOutputDevice@@PAVFOutputDeviceError@@PAVFFeedbackContext@@PAVFFileManager@@P6APAVFConfigCache@@XZH@Z
// KnowWonder appInit (Core.dll!0x54980): skips the first token of CmdLine (the program name, quoted or not),
// builds the ini names as `%s%s.ini` % (appUserDir(), InPackage) and `%sUser.ini` % appUserDir() unless INI= /
// USERINI= are given, copies Default.ini / DefUser.ini through GFileManager when missing and RequireConfig.
CORE_IMPORT void appInit(const TCHAR* InPackage, const TCHAR* InCmdLine, FMalloc* InMalloc, FOutputDevice* InLog,
	FOutputDeviceError* InError, FFeedbackContext* InWarn, FFileManager* InFileManager,
	FConfigCache* (*ConfigFactory)(), UBOOL RequireConfig);
CORE_IMPORT void appPreExit();
CORE_IMPORT void appExit();
CORE_IMPORT const TCHAR* appCmdLine();
CORE_IMPORT const TCHAR* appBaseDir();
CORE_IMPORT UBOOL ParseParam(const TCHAR* Stream, const TCHAR* Param);
CORE_IMPORT void appRequestExit(UBOOL Force);
CORE_IMPORT void appSleep(FLOAT Seconds);

class UObject {
public:
	// ?StaticLoadClass@UObject@@SAPAVUClass@@PAV2@PAV1@PBG2KPAVUPackageMap@@@Z
	CORE_IMPORT static UClass* StaticLoadClass(UClass* BaseClass, UObject* InOuter, const TCHAR* Name, const TCHAR* Filename, DWORD LoadFlags, UPackageMap* Sandbox);
	// ?StaticConstructObject@UObject@@SAPAV1@PAVUClass@@PAV1@VFName@@K1PAVFOutputDevice@@@Z
	CORE_IMPORT static UObject* StaticConstructObject(UClass* Class, UObject* InOuter, FName Name, DWORD SetFlags, UObject* Template, FOutputDevice* Error);
	CORE_IMPORT static UPackage* GetTransientPackage();
	CORE_IMPORT static UBOOL StaticExec(const TCHAR* Cmd, FOutputDevice& Ar);
	CORE_IMPORT UClass* GetClass() const;                         // ?GetClass@UObject@@QBEPAVUClass@@XZ
	CORE_IMPORT const TCHAR* GetName() const;                     // ?GetName@UObject@@QBEPBGXZ
	CORE_IMPORT const TCHAR* GetFullName(TCHAR* Str) const;       // ?GetFullName@UObject@@QBEPBGPAG@Z
	CORE_IMPORT const TCHAR* GetPathName(UObject* StopOuter, TCHAR* Str) const; // ?GetPathName@UObject@@QBEPBGPAV1@PAG@Z
	CORE_IMPORT UField* FindObjectField(FName InName, UBOOL Global); // ?FindObjectField@UObject@@QAEPAVUField@@VFName@@H@Z
	CORE_IMPORT UBOOL IsA(UClass* SomeBaseClass) const;           // ?IsA@UObject@@QBEHPAVUClass@@@Z
};
#define LOAD_NoFail 0x0001

// UProperty data used by the recorder: ElementSize at +0x38 and Offset at +0x48, read from
// UProperty::ExportText (Core.dll!0x6ccd0: `Data + this[+0x48] + Index * this[+0x38]`).
// Reflection walk (UStruct::SerializeBin, Core.dll!0x29550, and UObject::IsA, Core.dll!0x16df0):
// UObject::Name (FName) +0x20, UObject::Class +0x24, UField::SuperField +0x28, UField::Next +0x2c,
// UStruct::Children +0x38, UProperty::ArrayDim +0x34, ElementSize +0x38, PropertyFlags +0x3c, Offset +0x48.
// (UObject::FindObjectField only searches the function hash VfHash, so it does not find properties.)
#define UOBJECT_NAME_OFS 0x20
#define UOBJECT_CLASS_OFS 0x24
#define UFIELD_SUPERFIELD_OFS 0x28
#define UFIELD_NEXT_OFS 0x2c
#define USTRUCT_CHILDREN_OFS 0x38
#define UPROPERTY_ELEMENTSIZE_OFS 0x38
#define UPROPERTY_OFFSET_OFS 0x48

// Window.dll
__declspec(dllimport) void InitWindowing();                       // ?InitWindowing@@YAXXZ

// Engine.dll
class UGameEngine {
public:
	__declspec(dllimport) static UClass* StaticClass();            // ?StaticClass@UGameEngine@@SAPAVUClass@@XZ
};

// Input enums (stock UE1 EInputAction; EInputKey values equal Windows virtual-key codes for keyboard keys).
enum EInputAction { IST_None = 0, IST_Press = 1, IST_Hold = 2, IST_Release = 3, IST_Axis = 4 };
