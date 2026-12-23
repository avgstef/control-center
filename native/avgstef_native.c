/* avgstef_native.dll: two things that need Windows' C interfaces.
 *
 * 1. Tracing. Windows itself reports every picture a program shows and every network packet it sends (Event Tracing for
 *    Windows, the same source PresentMon and Resource Monitor use). Nothing is loaded into a game. Needs administrator rights.
 * 2. A graphics card test. It keeps the card busy, writes a pattern to its memory, reads it back and counts wrong values.
 *
 * Build: see build.sh.
 */
#define COBJMACROS
#define INITGUID
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <evntrace.h>
#include <evntcons.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <dxgi1_2.h>
#include <stdint.h>
#include <string.h>
#include <stdlib.h>

#define API __declspec(dllexport)

#ifndef EVENT_FILTER_TYPE_EVENT_ID /* missing in some mingw headers */
#define EVENT_FILTER_TYPE_EVENT_ID 0x80000200
typedef struct { BOOLEAN FilterIn; UCHAR Reserved; USHORT Count; USHORT Events[1]; } EVENT_FILTER_EVENT_ID;
#endif

/* ------------------------------------------------------------------ tracing */

typedef struct { int64_t time; uint32_t process; uint32_t source; } Frame; /* time in 100 ns; source 1 = DXGI, 2 = Direct3D 9, 3 = kernel */
typedef struct { uint32_t process; uint32_t reserved; uint64_t sent; uint64_t received; } Traffic;

enum { FRAMES = 0, NETWORK = 1, SESSIONS = 2 };

static const GUID ProviderDxgi = {0xCA11C036, 0x0102, 0x4A2D, {0xA6, 0xAD, 0xF0, 0x3C, 0xFE, 0xD5, 0xD3, 0xC9}};
static const GUID ProviderD3D9 = {0x783ACA0A, 0x790E, 0x4D7F, {0x84, 0x51, 0xAA, 0x85, 0x05, 0x11, 0xC6, 0xB9}};
static const GUID ProviderKernel = {0x802EC45A, 0x1E99, 0x4B83, {0x99, 0x20, 0x87, 0xC9, 0x82, 0x77, 0xBA, 0x9D}};
static const GUID ProviderNetwork = {0x7DD42A49, 0x5329, 0x4832, {0x8D, 0xFD, 0x43, 0xD9, 0x79, 0x15, 0x3A, 0x88}};
static const wchar_t *SessionNames[SESSIONS] = {L"avgstef frames", L"avgstef network"};

typedef struct {
    TRACEHANDLE session, consumer;
    HANDLE thread;
} Session;

static Session sessions[SESSIONS];
static INIT_ONCE once = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION gate;

#define RING 65536
static Frame frames[RING];
static uint32_t frame_head, frame_tail;

#define PROCESSES 1024
static Traffic traffic[PROCESSES];
static int traffic_count;

static BOOL CALLBACK init(PINIT_ONCE o, PVOID p, PVOID *c) { (void)o; (void)p; (void)c; InitializeCriticalSection(&gate); return TRUE; }
static void ready(void) { InitOnceExecuteOnce(&once, init, NULL, NULL); }

static void add_frame(EVENT_RECORD *e, uint32_t source)
{
    EnterCriticalSection(&gate);
    frames[frame_head % RING] = (Frame){e->EventHeader.TimeStamp.QuadPart, e->EventHeader.ProcessId, source};
    frame_head++;
    if (frame_head - frame_tail > RING) frame_tail = frame_head - RING;
    LeaveCriticalSection(&gate);
}

static void add_traffic(uint32_t process, uint32_t bytes, int sent)
{
    EnterCriticalSection(&gate);
    int i = 0;
    while (i < traffic_count && traffic[i].process != process) i++;
    if (i == traffic_count && i < PROCESSES) traffic[traffic_count++] = (Traffic){process, 0, 0, 0};
    if (i < traffic_count) { if (sent) traffic[i].sent += bytes; else traffic[i].received += bytes; }
    LeaveCriticalSection(&gate);
}

static void WINAPI on_event(EVENT_RECORD *e)
{
    const GUID *provider = &e->EventHeader.ProviderId;
    USHORT id = e->EventHeader.EventDescriptor.Id;
    const BYTE *data = e->UserData;
    if (IsEqualGUID(provider, &ProviderDxgi)) {
        if (id == 42 || id == 55) {
            /* swap chain pointer, then the flags; bit 0 is only a test and shows nothing */
            int pointer = (e->EventHeader.Flags & EVENT_HEADER_FLAG_32_BIT_HEADER) ? 4 : 8;
            uint32_t flags = 0;
            if (e->UserDataLength >= pointer + 4) memcpy(&flags, data + pointer, 4);
            if (!(flags & 1)) add_frame(e, 1);
        }
    } else if (IsEqualGUID(provider, &ProviderD3D9)) {
        if (id == 1) add_frame(e, 2);
    } else if (IsEqualGUID(provider, &ProviderKernel)) {
        if (id == 184) add_frame(e, 3);
    } else if (IsEqualGUID(provider, &ProviderNetwork)) {
        int sent = id == 10 || id == 26 || id == 42 || id == 58;
        int received = id == 11 || id == 27 || id == 43 || id == 59;
        if ((sent || received) && e->UserDataLength >= 8) {
            uint32_t process, bytes;
            memcpy(&process, data, 4);
            memcpy(&bytes, data + 4, 4);
            add_traffic(process, bytes, sent);
        }
    }
}

static DWORD WINAPI pump(void *p)
{
    TRACEHANDLE h = ((Session *)p)->consumer;
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
    ProcessTrace(&h, 1, NULL, NULL);
    return 0;
}

typedef struct { EVENT_TRACE_PROPERTIES p; wchar_t name[64]; } Properties;

static void fill(Properties *q)
{
    memset(q, 0, sizeof *q);
    q->p.Wnode.BufferSize = sizeof *q;
    q->p.Wnode.Flags = WNODE_FLAG_TRACED_GUID;
    q->p.Wnode.ClientContext = 1;
    q->p.LogFileMode = EVENT_TRACE_REAL_TIME_MODE;
    q->p.BufferSize = 64;
    q->p.MinimumBuffers = 32;
    q->p.MaximumBuffers = 128;
    q->p.FlushTimer = 1;
    q->p.LoggerNameOffset = offsetof(Properties, name);
}

static ULONG enable(TRACEHANDLE session, const GUID *provider, ULONGLONG keyword, const USHORT *ids, USHORT count)
{
    BYTE storage[sizeof(EVENT_FILTER_EVENT_ID) + (16 * sizeof(USHORT))];
    EVENT_FILTER_EVENT_ID *list = (EVENT_FILTER_EVENT_ID *)storage;
    list->FilterIn = TRUE;
    list->Reserved = 0;
    list->Count = count;
    for (int i = 0; i < count; i++) list->Events[i] = ids[i];
    EVENT_FILTER_DESCRIPTOR filter = {(ULONGLONG)(ULONG_PTR)list, (ULONG)(offsetof(EVENT_FILTER_EVENT_ID, Events) + (count * sizeof(USHORT))), EVENT_FILTER_TYPE_EVENT_ID};
    ENABLE_TRACE_PARAMETERS parameters = {0};
    parameters.Version = ENABLE_TRACE_PARAMETERS_VERSION_2;
    parameters.EnableFilterDesc = &filter;
    parameters.FilterDescCount = 1;
    return EnableTraceEx2(session, provider, EVENT_CONTROL_CODE_ENABLE_PROVIDER, TRACE_LEVEL_INFORMATION, keyword, 0, 0, &parameters);
}

API void avgstef_trace_stop(int which)
{
    if (which < 0 || which >= SESSIONS || !sessions[which].session) return;
    Session *s = &sessions[which];
    Properties q;
    fill(&q);
    ControlTraceW(s->session, NULL, &q.p, EVENT_TRACE_CONTROL_STOP);
    if (s->consumer != INVALID_PROCESSTRACE_HANDLE) CloseTrace(s->consumer);
    if (s->thread) { WaitForSingleObject(s->thread, 5000); CloseHandle(s->thread); }
    memset(s, 0, sizeof *s);
}

/* Returns 0 or a Windows error code; 5 means administrator rights are missing. */
API int avgstef_trace_start(int which)
{
    ready();
    if (which < 0 || which >= SESSIONS) return ERROR_INVALID_PARAMETER;
    if (sessions[which].session) return 0;
    Session *s = &sessions[which];
    Properties q;
    fill(&q);
    ULONG error = StartTraceW(&s->session, SessionNames[which], &q.p);
    if (error == ERROR_ALREADY_EXISTS) {
        /* left over from an avgstef that was ended */
        fill(&q);
        ControlTraceW(0, SessionNames[which], &q.p, EVENT_TRACE_CONTROL_STOP);
        fill(&q);
        error = StartTraceW(&s->session, SessionNames[which], &q.p);
    }
    if (error) { s->session = 0; return (int)error; }

    if (which == FRAMES) {
        static const USHORT dxgi[] = {42, 55}, d3d9[] = {1}, kernel[] = {184};
        error = enable(s->session, &ProviderDxgi, 0x8000000000000002ULL, dxgi, 2);
        if (!error) error = enable(s->session, &ProviderD3D9, 0x8000000000000002ULL, d3d9, 1);
        if (!error) error = enable(s->session, &ProviderKernel, 0x8000001ULL, kernel, 1);
    } else {
        static const USHORT ids[] = {10, 11, 26, 27, 42, 43, 58, 59};
        error = enable(s->session, &ProviderNetwork, 0x30ULL, ids, 8);
    }

    EVENT_TRACE_LOGFILEW log = {0};
    log.LoggerName = (wchar_t *)SessionNames[which];
    log.ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD;
    log.EventRecordCallback = on_event;
    s->consumer = error ? INVALID_PROCESSTRACE_HANDLE : OpenTraceW(&log);
    if (!error && s->consumer == INVALID_PROCESSTRACE_HANDLE) error = GetLastError();
    if (!error) {
        s->thread = CreateThread(NULL, 0, pump, s, 0, NULL);
        if (!s->thread) error = GetLastError();
    }
    if (error) avgstef_trace_stop(which);
    return (int)error;
}

/* Copies the pictures reported since the last call and returns how many. */
API int avgstef_trace_frames(Frame *target, int capacity)
{
    ready();
    int count = 0;
    EnterCriticalSection(&gate);
    while (count < capacity && frame_tail != frame_head) target[count++] = frames[frame_tail++ % RING];
    LeaveCriticalSection(&gate);
    return count;
}

/* Copies the bytes per program since the last call and returns how many programs. */
API int avgstef_trace_traffic(Traffic *target, int capacity)
{
    ready();
    EnterCriticalSection(&gate);
    int count = traffic_count < capacity ? traffic_count : capacity;
    memcpy(target, traffic, (size_t)count * sizeof *target);
    traffic_count = 0;
    LeaveCriticalSection(&gate);
    return count;
}

/* ------------------------------------------------------------------ graphics card test */

static const char Shader[] =
"cbuffer Settings : register(b0) { uint epoch; uint words; uint rounds; uint start; };\n"
"RWStructuredBuffer<uint> memory : register(u0);\n"
"RWStructuredBuffer<uint> result : register(u1);\n"
"uint mix(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }\n"
"uint pattern(uint i) { return mix(i ^ (epoch * 0x9e3779b9u)); }\n"
"[numthreads(256, 1, 1)] void fill(uint3 id : SV_DispatchThreadID) { uint i = start + id.x; if (i < words) memory[i] = pattern(i); }\n"
"[numthreads(256, 1, 1)] void check(uint3 id : SV_DispatchThreadID)\n"
"{\n"
"    uint wrong = 0; uint at = mix(id.x + start); float4 a = float4(0.11, 0.23, 0.37, 0.53) + (id.x & 255) * 0.001; uint sum = 0;\n"
"    [loop] for (uint i = 0; i < rounds; i++)\n"
"    {\n"
"        at = mix(at + i); uint place = at % words;\n"
"        wrong += memory[place] != pattern(place) ? 1u : 0u;\n"
"        [unroll] for (uint k = 0; k < 8; k++) { a = mad(a, float4(1.01, 0.99, 1.02, 0.98), float4(0.3, 0.1, 0.2, 0.4)); a = frac(a * a.yzwx + a.wxyz); }\n"
"        sum += asuint(a.x) ^ asuint(a.y) ^ asuint(a.z) ^ asuint(a.w);\n"
"    }\n"
"    if (wrong) InterlockedAdd(result[0], wrong);\n"
"    InterlockedAdd(result[1], sum);\n"
"}\n";

typedef struct { uint32_t epoch, words, rounds, start; } Settings;

typedef struct {
    ID3D11Device *device;
    ID3D11DeviceContext *context;
    ID3D11ComputeShader *fill, *check;
    ID3D11Buffer *memory, *result, *readback, *settings;
    ID3D11UnorderedAccessView *views[2];
    ID3D11Query *done;
    uint32_t words, rounds, epoch, expected;
    int has_expected;
    volatile LONG cancel;
} Test;

#define FREE(x) do { if (x) { IUnknown_Release((IUnknown *)(x)); (x) = NULL; } } while (0)

API void avgstef_gpu_close(Test *t)
{
    if (!t) return;
    FREE(t->done); FREE(t->views[0]); FREE(t->views[1]); FREE(t->settings); FREE(t->readback); FREE(t->result); FREE(t->memory);
    FREE(t->check); FREE(t->fill); FREE(t->context); FREE(t->device);
    free(t);
}

static HRESULT buffer(Test *t, uint32_t bytes, D3D11_USAGE usage, UINT bind, UINT access, int structured, ID3D11Buffer **out)
{
    D3D11_BUFFER_DESC d = {bytes, usage, bind, access, structured ? D3D11_RESOURCE_MISC_BUFFER_STRUCTURED : 0, structured ? 4 : 0};
    return ID3D11Device_CreateBuffer(t->device, &d, NULL, out);
}

static HRESULT shader(Test *t, const char *entry, ID3D11ComputeShader **out)
{
    ID3DBlob *code = NULL, *errors = NULL;
    HRESULT hr = D3DCompile(Shader, sizeof Shader - 1, NULL, NULL, NULL, entry, "cs_5_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &code, &errors);
    if (SUCCEEDED(hr)) hr = ID3D11Device_CreateComputeShader(t->device, ID3D10Blob_GetBufferPointer(code), ID3D10Blob_GetBufferSize(code), NULL, out);
    FREE(code); FREE(errors);
    return hr;
}

/* The adapter with the given PCI vendor (0 = any real one) and the most memory. */
static IDXGIAdapter1 *adapter(uint32_t vendor)
{
    IDXGIFactory1 *factory = NULL;
    IDXGIAdapter1 *best = NULL, *a = NULL;
    SIZE_T most = 0;
    if (FAILED(CreateDXGIFactory1(&IID_IDXGIFactory1, (void **)&factory))) return NULL;
    for (UINT i = 0; IDXGIFactory1_EnumAdapters1(factory, i, &a) == S_OK; i++) {
        DXGI_ADAPTER_DESC1 d;
        IDXGIAdapter1_GetDesc1(a, &d);
        if (!(d.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) && (!vendor || d.VendorId == vendor) && (!best || d.DedicatedVideoMemory > most)) {
            FREE(best);
            best = a;
            most = d.DedicatedVideoMemory;
        } else FREE(a);
    }
    FREE(factory);
    return best;
}

/* software = 1 uses Windows' software renderer, for checking the test itself. */
API int avgstef_gpu_open(uint32_t vendor, int software, uint32_t megabytes, Test **out)
{
    static const D3D_FEATURE_LEVEL level = D3D_FEATURE_LEVEL_11_0;
    *out = NULL;
    Test *t = calloc(1, sizeof *t);
    if (!t) return E_OUTOFMEMORY;
    IDXGIAdapter1 *a = software ? NULL : adapter(vendor);
    HRESULT hr = !software && !a ? DXGI_ERROR_NOT_FOUND
        : D3D11CreateDevice((IDXGIAdapter *)a, software ? D3D_DRIVER_TYPE_WARP : D3D_DRIVER_TYPE_UNKNOWN, NULL, 0, &level, 1, D3D11_SDK_VERSION, &t->device, NULL, &t->context);
    FREE(a);
    if (SUCCEEDED(hr)) hr = shader(t, "fill", &t->fill);
    if (SUCCEEDED(hr)) hr = shader(t, "check", &t->check);
    /* less memory when the card has not enough free */
    HRESULT made = E_FAIL;
    for (; SUCCEEDED(hr) && megabytes >= 16; megabytes /= 2) {
        t->words = megabytes * 262144;
        made = buffer(t, megabytes << 20, D3D11_USAGE_DEFAULT, D3D11_BIND_UNORDERED_ACCESS, 0, 1, &t->memory);
        if (SUCCEEDED(made)) break;
    }
    if (SUCCEEDED(hr)) hr = made;
    if (SUCCEEDED(hr)) hr = buffer(t, 16, D3D11_USAGE_DEFAULT, D3D11_BIND_UNORDERED_ACCESS, 0, 1, &t->result);
    if (SUCCEEDED(hr)) hr = buffer(t, 16, D3D11_USAGE_STAGING, 0, D3D11_CPU_ACCESS_READ, 0, &t->readback);
    if (SUCCEEDED(hr)) hr = buffer(t, sizeof(Settings), D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, &t->settings);
    if (SUCCEEDED(hr)) hr = ID3D11Device_CreateUnorderedAccessView(t->device, (ID3D11Resource *)t->memory, NULL, &t->views[0]);
    if (SUCCEEDED(hr)) hr = ID3D11Device_CreateUnorderedAccessView(t->device, (ID3D11Resource *)t->result, NULL, &t->views[1]);
    if (FAILED(hr)) { avgstef_gpu_close(t); return hr; }
    t->rounds = 16;
    *out = t;
    return 0;
}

API void avgstef_gpu_cancel(Test *t) { if (t) InterlockedExchange(&t->cancel, 1); }

static void bind(Test *t, ID3D11ComputeShader *s, uint32_t start)
{
    Settings v = {t->epoch, t->words, t->rounds, start};
    ID3D11DeviceContext_UpdateSubresource(t->context, (ID3D11Resource *)t->settings, 0, NULL, &v, 0, 0);
    ID3D11DeviceContext_CSSetShader(t->context, s, NULL, 0);
    ID3D11DeviceContext_CSSetConstantBuffers(t->context, 0, 1, &t->settings);
    ID3D11DeviceContext_CSSetUnorderedAccessViews(t->context, 0, 2, t->views, NULL);
}

static double seconds(void)
{
    LARGE_INTEGER now, f;
    QueryPerformanceCounter(&now);
    QueryPerformanceFrequency(&f);
    return (double)now.QuadPart / (double)f.QuadPart;
}

/* Runs for about the given time. wrong: values that were not what was written, or calculations that differ.
 * score: millions of checked steps per second. Returns 0, 1 when cancelled, or an error (0x887A.... = the driver gave up). */
API int avgstef_gpu_run(Test *t, double duration, uint64_t *wrong, double *score)
{
    const uint32_t groups = 1024;
    double started = seconds(), busy = 0, steps = 0;
    *wrong = 0;
    *score = 0;
    t->cancel = 0;
    int pass = 0;
    while (seconds() - started < duration) {
        if (t->cancel) return 1;
        if (pass % 64 == 0) {
            /* a new pattern, so writing is tested as well */
            t->epoch = (uint32_t)(pass / 64) % 4 + 1;
            t->has_expected = 0;
            for (uint32_t at = 0; at < t->words; at += 256 * 65535u) {
                uint32_t left = (t->words - at + 255) / 256;
                bind(t, t->fill, at);
                ID3D11DeviceContext_Dispatch(t->context, left > 65535 ? 65535 : left, 1, 1);
            }
        }
        static const UINT zero[4] = {0, 0, 0, 0};
        ID3D11DeviceContext_ClearUnorderedAccessViewUint(t->context, t->views[1], zero);
        bind(t, t->check, 7);
        double before = seconds();
        ID3D11DeviceContext_Dispatch(t->context, groups, 1, 1);
        ID3D11DeviceContext_CopyResource(t->context, (ID3D11Resource *)t->readback, (ID3D11Resource *)t->result);
        D3D11_MAPPED_SUBRESOURCE m;
        HRESULT hr = ID3D11DeviceContext_Map(t->context, (ID3D11Resource *)t->readback, 0, D3D11_MAP_READ, 0, &m);
        if (FAILED(hr)) {
            HRESULT reason = ID3D11Device_GetDeviceRemovedReason(t->device);
            return FAILED(reason) ? reason : hr;
        }
        uint32_t found[2];
        memcpy(found, m.pData, sizeof found);
        ID3D11DeviceContext_Unmap(t->context, (ID3D11Resource *)t->readback, 0);
        double took = seconds() - before;
        *wrong += found[0];
        if (!t->has_expected) { t->expected = found[1]; t->has_expected = 1; }
        else if (t->expected != found[1]) (*wrong)++;
        if (pass % 64 != 0) { busy += took; steps += (double)groups * 256 * t->rounds; }
        pass++;
        /* about 12 ms per step keeps the desktop usable and stays far from the 2 s limit of Windows */
        if (pass < 40 && took < 0.006 && t->rounds < 1u << 16) { t->rounds *= 2; t->has_expected = 0; busy = steps = 0; }
        else if (took > 0.040 && t->rounds > 1) { t->rounds /= 2; t->has_expected = 0; busy = steps = 0; }
    }
    HRESULT reason = ID3D11Device_GetDeviceRemovedReason(t->device);
    if (FAILED(reason)) return reason;
    *score = busy > 0 ? steps / busy / 1e6 : 0;
    return 0;
}

/* Shows pictures in a hidden window at a steady pace; only used by avgstef's own tests of the frame counter. */
API int avgstef_present_selftest(int count, int milliseconds)
{
    HWND w = CreateWindowExW(WS_EX_TOOLWINDOW, L"STATIC", L"avgstef test", WS_POPUP, 0, 0, 64, 64, NULL, NULL, NULL, NULL);
    DXGI_SWAP_CHAIN_DESC d = {0};
    d.BufferDesc.Width = d.BufferDesc.Height = 64;
    d.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    d.SampleDesc.Count = 1;
    d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    d.BufferCount = 1;
    d.OutputWindow = w;
    d.Windowed = TRUE;
    IDXGISwapChain *chain = NULL;
    ID3D11Device *device = NULL;
    ID3D11DeviceContext *context = NULL;
    HRESULT hr = D3D11CreateDeviceAndSwapChain(NULL, D3D_DRIVER_TYPE_WARP, NULL, 0, NULL, 0, D3D11_SDK_VERSION, &d, &chain, &device, NULL, &context);
    for (int i = 0; SUCCEEDED(hr) && i < count; i++) { hr = IDXGISwapChain_Present(chain, 0, 0); Sleep((DWORD)milliseconds); }
    FREE(chain); FREE(context); FREE(device);
    DestroyWindow(w);
    return hr;
}
