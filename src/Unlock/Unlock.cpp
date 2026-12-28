// RevoScope - Unlock PC: a sign-in option for Windows' lock and sign-in screens, fed by the phone link service.
// Shows nothing and does nothing until the service hands over a sign-in, so the PIN and the password work as always.
// Only for signing in and unlocking. Never for permission prompts: SetUsageScenario refuses those.
// Pipe RevoScopeUnlock: one message, a DWORD with the byte count, then UTF-16 "domain\0user\0password\0".
#define SECURITY_WIN32
#include <windows.h>
#include <new>
#include <credentialprovider.h>
#include <ntsecapi.h>
#include <strsafe.h>
#pragma comment(lib, "secur32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shlwapi.lib")
extern "C" __declspec(dllimport) HRESULT __stdcall SHStrDupW(LPCWSTR, LPWSTR*);

// {7C1B5C0E-5D0B-4B0E-9C53-2E8A6F41D7B9}
static const CLSID Me = { 0x7c1b5c0e, 0x5d0b, 0x4b0e, { 0x9c, 0x53, 0x2e, 0x8a, 0x6f, 0x41, 0xd7, 0xb9 } };
static const wchar_t* PipeName = L"\\\\.\\pipe\\RevoScopeUnlock";
static long refs = 0;
static const DWORD Most = 2048;   // bytes

struct SignIn   // wiped as soon as it was used
{
    wchar_t all[Most / 2]; const wchar_t *domain, *user, *password; bool full;
    void Clear() { SecureZeroMemory(this, sizeof(*this)); }
    bool Read(DWORD bytes)   // three texts, each with its end
    {
        DWORD n = bytes / 2, ends = 0; if (bytes % 2 || n < 4 || n > Most / 2 || all[n - 1]) return false;
        const wchar_t* t[3] = { all, 0, 0 };
        for (DWORD i = 0; i < n; i++) if (!all[i]) { if (++ends < 3) { if (i + 1 >= n) return false; t[ends] = all + i + 1; } else if (i != n - 1) return false; }
        if (ends != 3 || !*t[1]) return false; domain = t[0]; user = t[1]; password = t[2]; full = true; return true;
    }
};

static bool FromService(HANDLE pipe)   // the other end has to be RevoScope's own service, not a program that took the name
{
#ifdef TESTPIPE
    return true;
#else
    ULONG pid = 0; if (!GetNamedPipeServerProcessId(pipe, &pid) || !pid) return false; bool ok = false;
    SC_HANDLE m = OpenSCManagerW(0, 0, SC_MANAGER_CONNECT); if (!m) return false;
    SC_HANDLE s = OpenServiceW(m, L"RevoScopeLink", SERVICE_QUERY_STATUS);
    if (s) { SERVICE_STATUS_PROCESS p; DWORD n; ok = QueryServiceStatusEx(s, SC_STATUS_PROCESS_INFO, (BYTE*)&p, sizeof(p), &n) && p.dwCurrentState == SERVICE_RUNNING && p.dwProcessId == pid; CloseServiceHandle(s); }
    CloseServiceHandle(m); return ok;
#endif
}

static HRESULT Pack(const SignIn& s, CREDENTIAL_PROVIDER_USAGE_SCENARIO use, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* out)
{
    const wchar_t* t[3] = { s.domain, s.user, s.password }; USHORT n[3]; DWORD size = sizeof(KERB_INTERACTIVE_UNLOCK_LOGON);
    for (int i = 0; i < 3; i++) { n[i] = (USHORT)(lstrlenW(t[i]) * 2); size += n[i]; }
    BYTE* b = (BYTE*)CoTaskMemAlloc(size); if (!b) return E_OUTOFMEMORY; ZeroMemory(b, size);
    KERB_INTERACTIVE_LOGON* k = &((KERB_INTERACTIVE_UNLOCK_LOGON*)b)->Logon; k->MessageType = use == CPUS_UNLOCK_WORKSTATION ? KerbWorkstationUnlockLogon : KerbInteractiveLogon;
    UNICODE_STRING* u[3] = { &k->LogonDomainName, &k->UserName, &k->Password }; DWORD at = sizeof(KERB_INTERACTIVE_UNLOCK_LOGON);
    for (int i = 0; i < 3; i++) { CopyMemory(b + at, t[i], n[i]); u[i]->Length = u[i]->MaximumLength = n[i]; u[i]->Buffer = (PWSTR)(ULONG_PTR)at; at += n[i]; }
    HANDLE lsa; ULONG pack = 0; NTSTATUS st = LsaConnectUntrusted(&lsa);
    if (st == 0) { LSA_STRING name = { 9, 10, (PCHAR)"Negotiate" }; st = LsaLookupAuthenticationPackage(lsa, &name, &pack); LsaDeregisterLogonProcess(lsa); }
    if (st != 0) { SecureZeroMemory(b, size); CoTaskMemFree(b); return HRESULT_FROM_NT(st); }
    out->ulAuthenticationPackage = pack; out->clsidCredentialProvider = Me; out->cbSerialization = size; out->rgbSerialization = b; return S_OK;
}

static const CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR Fields[] = { { 0, CPFT_LARGE_TEXT, (LPWSTR)L"RevoScope" }, { 1, CPFT_SMALL_TEXT, (LPWSTR)L"Unlocked with your phone" } };

class Tile : public ICredentialProviderCredential
{
    long n; SignIn s; CREDENTIAL_PROVIDER_USAGE_SCENARIO use;
public:
    Tile(const SignIn& from, CREDENTIAL_PROVIDER_USAGE_SCENARIO u) : n(1), use(u) { InterlockedIncrement(&refs); s = from; s.domain = s.all + (from.domain - from.all); s.user = s.all + (from.user - from.all); s.password = s.all + (from.password - from.all); }
    ~Tile() { s.Clear(); InterlockedDecrement(&refs); }
    IFACEMETHODIMP QueryInterface(REFIID r, void** p) { if (!p) return E_POINTER; if (r == IID_IUnknown || r == IID_ICredentialProviderCredential) { *p = static_cast<ICredentialProviderCredential*>(this); AddRef(); return S_OK; } *p = 0; return E_NOINTERFACE; }
    IFACEMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&n); }
    IFACEMETHODIMP_(ULONG) Release() { long left = InterlockedDecrement(&n); if (!left) delete this; return left; }
    IFACEMETHODIMP Advise(ICredentialProviderCredentialEvents*) { return S_OK; }
    IFACEMETHODIMP UnAdvise() { return S_OK; }
    IFACEMETHODIMP SetSelected(BOOL* go) { *go = s.full; return S_OK; }
    IFACEMETHODIMP SetDeselected() { return S_OK; }
    IFACEMETHODIMP GetFieldState(DWORD f, CREDENTIAL_PROVIDER_FIELD_STATE* a, CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* b) { if (f > 1) return E_INVALIDARG; *a = f ? CPFS_DISPLAY_IN_SELECTED_TILE : CPFS_DISPLAY_IN_BOTH; *b = CPFIS_NONE; return S_OK; }
    IFACEMETHODIMP GetStringValue(DWORD f, LPWSTR* p) { return f > 1 ? E_INVALIDARG : SHStrDupW(Fields[f].pszLabel, p); }
    IFACEMETHODIMP GetBitmapValue(DWORD, HBITMAP*) { return E_NOTIMPL; }
    IFACEMETHODIMP GetCheckboxValue(DWORD, BOOL*, LPWSTR*) { return E_NOTIMPL; }
    IFACEMETHODIMP GetSubmitButtonValue(DWORD, DWORD*) { return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueCount(DWORD, DWORD*, DWORD*) { return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueAt(DWORD, DWORD, LPWSTR*) { return E_NOTIMPL; }
    IFACEMETHODIMP SetStringValue(DWORD, LPCWSTR) { return E_NOTIMPL; }
    IFACEMETHODIMP SetCheckboxValue(DWORD, BOOL) { return E_NOTIMPL; }
    IFACEMETHODIMP SetComboBoxSelectedValue(DWORD, DWORD) { return E_NOTIMPL; }
    IFACEMETHODIMP CommandLinkClicked(DWORD) { return E_NOTIMPL; }
    IFACEMETHODIMP GetSerialization(CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* r, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* out, LPWSTR* text, CREDENTIAL_PROVIDER_STATUS_ICON* icon)
    {
        *text = 0; *icon = CPSI_NONE; *r = CPGSR_NO_CREDENTIAL_NOT_FINISHED; if (!s.full) return S_OK;
        HRESULT h = Pack(s, use, out); s.Clear(); if (SUCCEEDED(h)) *r = CPGSR_RETURN_CREDENTIAL_FINISHED; return h;   // used once, never tried again
    }
    IFACEMETHODIMP ReportResult(NTSTATUS st, NTSTATUS, LPWSTR* text, CREDENTIAL_PROVIDER_STATUS_ICON* icon) { *text = 0; *icon = CPSI_NONE; if (st < 0) { *icon = CPSI_ERROR; SHStrDupW(L"Your phone couldn't sign you in. Use your PIN or password.", text); } return S_OK; }
};

class Provider : public ICredentialProvider
{
    long n; CREDENTIAL_PROVIDER_USAGE_SCENARIO use; ICredentialProviderEvents* events; UINT_PTR context; HANDLE thread, stop; SRWLOCK lock; SignIn got; Tile* tile;

    bool Wait(HANDLE file, OVERLAPPED* o, DWORD* did, DWORD ms) { HANDLE h[2] = { stop, o->hEvent }; if (WaitForMultipleObjects(2, h, FALSE, ms) != WAIT_OBJECT_0 + 1) { CancelIoEx(file, o); GetOverlappedResult(file, o, did, TRUE); return false; } return GetOverlappedResult(file, o, did, FALSE) != 0; }
    bool All(HANDLE f, void* to, DWORD bytes, DWORD ms)
    {
        for (DWORD at = 0; at < bytes; )
        {
            OVERLAPPED o = {}; o.hEvent = CreateEventW(0, TRUE, FALSE, 0); if (!o.hEvent) return false; DWORD did = 0; bool ok = ReadFile(f, (BYTE*)to + at, bytes - at, 0, &o) != 0;
            if (ok) ok = GetOverlappedResult(f, &o, &did, FALSE) != 0; else if (GetLastError() == ERROR_IO_PENDING) ok = Wait(f, &o, &did, ms);
            CloseHandle(o.hEvent); if (!ok || !did) return false; at += did;
        }
        return true;
    }
    void Listen()   // waits for the service as long as the screen is up
    {
        while (WaitForSingleObject(stop, 0) == WAIT_TIMEOUT)
        {
            HANDLE f = CreateFileW(PipeName, GENERIC_READ, 0, 0, OPEN_EXISTING, FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, 0);
            if (f != INVALID_HANDLE_VALUE)
            {
                SignIn s; s.Clear(); DWORD bytes = 0;
                if (FromService(f) && All(f, &bytes, 4, INFINITE) && bytes >= 8 && bytes <= Most && All(f, s.all, bytes, 3000) && s.Read(bytes)) Take(s);
                s.Clear(); CloseHandle(f);
            }
            if (WaitForSingleObject(stop, 1000) != WAIT_TIMEOUT) break;
        }
    }
    void Take(const SignIn& s)
    {
        ICredentialProviderEvents* e = 0; UINT_PTR c = 0; AcquireSRWLockExclusive(&lock);
        got.Clear(); got = s; got.domain = got.all + (s.domain - s.all); got.user = got.all + (s.user - s.all); got.password = got.all + (s.password - s.all);
        if (events) { e = events; e->AddRef(); c = context; } ReleaseSRWLockExclusive(&lock); if (e) { e->CredentialsChanged(c); e->Release(); }
    }
    static DWORD WINAPI Run(void* p) { HRESULT h = CoInitializeEx(0, COINIT_MULTITHREADED); ((Provider*)p)->Listen(); if (SUCCEEDED(h)) CoUninitialize(); return 0; }
    void End() { if (thread) { SetEvent(stop); WaitForSingleObject(thread, INFINITE); CloseHandle(thread); thread = 0; } if (stop) { CloseHandle(stop); stop = 0; } }
public:
    Provider() : n(1), use(CPUS_INVALID), events(0), context(0), thread(0), stop(0), tile(0) { InterlockedIncrement(&refs); InitializeSRWLock(&lock); got.Clear(); }
    ~Provider() { End(); if (events) events->Release(); if (tile) tile->Release(); got.Clear(); InterlockedDecrement(&refs); }
    IFACEMETHODIMP QueryInterface(REFIID r, void** p) { if (!p) return E_POINTER; if (r == IID_IUnknown || r == IID_ICredentialProvider) { *p = static_cast<ICredentialProvider*>(this); AddRef(); return S_OK; } *p = 0; return E_NOINTERFACE; }
    IFACEMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&n); }
    IFACEMETHODIMP_(ULONG) Release() { long left = InterlockedDecrement(&n); if (!left) delete this; return left; }
    IFACEMETHODIMP SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO u, DWORD) { if (u != CPUS_LOGON && u != CPUS_UNLOCK_WORKSTATION) return E_NOTIMPL; use = u; return S_OK; }
    IFACEMETHODIMP SetSerialization(const CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION*) { return E_NOTIMPL; }
    IFACEMETHODIMP Advise(ICredentialProviderEvents* e, UINT_PTR c)
    {
        AcquireSRWLockExclusive(&lock); if (events) events->Release(); events = e; if (e) e->AddRef(); context = c; ReleaseSRWLockExclusive(&lock);
        if (!thread) { stop = CreateEventW(0, TRUE, FALSE, 0); if (stop) thread = CreateThread(0, 0, Run, this, 0, 0); } return S_OK;
    }
    IFACEMETHODIMP UnAdvise()
    {
        AcquireSRWLockExclusive(&lock); ICredentialProviderEvents* e = events; events = 0; ReleaseSRWLockExclusive(&lock); End(); if (e) e->Release();
        AcquireSRWLockExclusive(&lock); got.Clear(); ReleaseSRWLockExclusive(&lock); return S_OK;
    }
    IFACEMETHODIMP GetFieldDescriptorCount(DWORD* c) { *c = 2; return S_OK; }
    IFACEMETHODIMP GetFieldDescriptorAt(DWORD i, CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** p)
    {
        if (i > 1 || !p) return E_INVALIDARG; CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR* f = (CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR*)CoTaskMemAlloc(sizeof(*f)); if (!f) return E_OUTOFMEMORY; *f = Fields[i];
        HRESULT h = SHStrDupW(Fields[i].pszLabel, &f->pszLabel); if (FAILED(h)) { CoTaskMemFree(f); return h; } *p = f; return S_OK;
    }
    IFACEMETHODIMP GetCredentialCount(DWORD* c, DWORD* first, BOOL* go)   // no tile at all until the phone sent something
    {
        AcquireSRWLockExclusive(&lock); if (tile) { tile->Release(); tile = 0; } if (got.full) { tile = new(std::nothrow) Tile(got, use); got.Clear(); }
        *c = tile ? 1 : 0; *first = tile ? 0 : CREDENTIAL_PROVIDER_NO_DEFAULT; *go = tile != 0; ReleaseSRWLockExclusive(&lock); return S_OK;
    }
    IFACEMETHODIMP GetCredentialAt(DWORD i, ICredentialProviderCredential** p) { if (!p) return E_POINTER; *p = 0; if (i || !tile) return E_INVALIDARG; tile->AddRef(); *p = tile; return S_OK; }
};

class Factory : public IClassFactory
{
public:
    IFACEMETHODIMP QueryInterface(REFIID r, void** p) { if (!p) return E_POINTER; if (r == IID_IUnknown || r == IID_IClassFactory) { *p = this; return S_OK; } *p = 0; return E_NOINTERFACE; }
    IFACEMETHODIMP_(ULONG) AddRef() { return 2; }
    IFACEMETHODIMP_(ULONG) Release() { return 1; }
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID r, void** p) { if (outer) return CLASS_E_NOAGGREGATION; Provider* v = new(std::nothrow) Provider(); if (!v) return E_OUTOFMEMORY; HRESULT h = v->QueryInterface(r, p); v->Release(); return h; }
    IFACEMETHODIMP LockServer(BOOL on) { if (on) InterlockedIncrement(&refs); else InterlockedDecrement(&refs); return S_OK; }
};
static Factory factory;

STDAPI DllGetClassObject(REFCLSID c, REFIID r, void** p) { if (c == Me) return factory.QueryInterface(r, p); *p = 0; return CLASS_E_CLASSNOTAVAILABLE; }
STDAPI DllCanUnloadNow() { return refs > 0 ? S_FALSE : S_OK; }
BOOL WINAPI DllMain(HINSTANCE h, DWORD why, void*) { if (why == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(h); return TRUE; }
