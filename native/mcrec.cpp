// MultiCam recorder: writes H.264 MP4 files with the encoder that is built into Windows
// (Media Foundation). Needs no extra downloads. Plain C functions, used by MultiCam.exe.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mferror.h>
#include <codecapi.h>
#include <propvarutil.h>
#include <cstdint>
#include <cstring>
#include <new>

#pragma comment(lib, "mfplat.lib")
#pragma comment(lib, "mfreadwrite.lib")
#pragma comment(lib, "mfuuid.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "propsys.lib")

#define MC_API extern "C" __declspec(dllexport)

namespace {

template <class T> void Release(T*& p) { if (p) { p->Release(); p = nullptr; } }

struct Writer
{
    IMFSinkWriter* sink = nullptr;
    DWORD stream = 0;
    int width = 0;
    int height = 0;
    LONGLONG frameDuration = 0;
};

} // namespace

// 1 if this Windows has an H.264 encoder, otherwise 0.
MC_API int __cdecl mcrec_available()
{
    if (FAILED(MFStartup(MF_VERSION, MFSTARTUP_LITE))) return 0;
    MFT_REGISTER_TYPE_INFO output = { MFMediaType_Video, MFVideoFormat_H264 };
    IMFActivate** activates = nullptr;
    UINT32 count = 0;
    HRESULT hr = MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER,
                           nullptr, &output, &activates, &count);
    if (SUCCEEDED(hr) && activates)
    {
        for (UINT32 i = 0; i < count; i++) activates[i]->Release();
        CoTaskMemFree(activates);
    }
    MFShutdown();
    return (SUCCEEDED(hr) && count > 0) ? 1 : 0;
}

// Starts a new file. Returns a handle, or null on failure (the reason goes to *error).
MC_API void* __cdecl mcrec_open(const wchar_t* path, int width, int height, int fps, int bitrate, long* error)
{
    if (error) *error = 0;
    HRESULT hr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
    if (FAILED(hr)) { if (error) *error = hr; return nullptr; }

    Writer* w = new (std::nothrow) Writer();
    if (!w) { MFShutdown(); if (error) *error = E_OUTOFMEMORY; return nullptr; }
    w->width = width;
    w->height = height;
    w->frameDuration = 10000000LL / fps;

    IMFAttributes* attributes = nullptr;
    IMFMediaType* out = nullptr;
    IMFMediaType* in = nullptr;

    hr = MFCreateAttributes(&attributes, 2);
    if (SUCCEEDED(hr)) hr = attributes->SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, FALSE);
    if (SUCCEEDED(hr)) hr = attributes->SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING, TRUE);
    if (SUCCEEDED(hr)) hr = MFCreateSinkWriterFromURL(path, nullptr, attributes, &w->sink);

    if (SUCCEEDED(hr)) hr = MFCreateMediaType(&out);
    if (SUCCEEDED(hr)) hr = out->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
    if (SUCCEEDED(hr)) hr = out->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264);
    if (SUCCEEDED(hr)) hr = out->SetUINT32(MF_MT_AVG_BITRATE, (UINT32)bitrate);
    if (SUCCEEDED(hr)) hr = out->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
    if (SUCCEEDED(hr)) hr = out->SetUINT32(MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_Main);
    if (SUCCEEDED(hr)) hr = MFSetAttributeSize(out, MF_MT_FRAME_SIZE, width, height);
    if (SUCCEEDED(hr)) hr = MFSetAttributeRatio(out, MF_MT_FRAME_RATE, fps, 1);
    if (SUCCEEDED(hr)) hr = MFSetAttributeRatio(out, MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
    if (SUCCEEDED(hr)) hr = w->sink->AddStream(out, &w->stream);

    // The picture arrives as 32-bit RGB. Windows stores that kind of picture bottom row first.
    if (SUCCEEDED(hr)) hr = MFCreateMediaType(&in);
    if (SUCCEEDED(hr)) hr = in->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
    if (SUCCEEDED(hr)) hr = in->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
    if (SUCCEEDED(hr)) hr = in->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
    if (SUCCEEDED(hr)) hr = MFSetAttributeSize(in, MF_MT_FRAME_SIZE, width, height);
    if (SUCCEEDED(hr)) hr = MFSetAttributeRatio(in, MF_MT_FRAME_RATE, fps, 1);
    if (SUCCEEDED(hr)) hr = MFSetAttributeRatio(in, MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
    if (SUCCEEDED(hr)) hr = w->sink->SetInputMediaType(w->stream, in, nullptr);
    if (SUCCEEDED(hr)) hr = w->sink->BeginWriting();

    Release(in);
    Release(out);
    Release(attributes);

    if (FAILED(hr))
    {
        if (error) *error = hr;
        Release(w->sink);
        delete w;
        MFShutdown();
        return nullptr;
    }
    return w;
}

// bgr24 is a top-down picture of width x height pixels, 3 bytes each (blue, green, red).
// time is in 100-nanosecond units, counted from the start of this file. Returns 0 if all is well.
MC_API long __cdecl mcrec_write(void* handle, const unsigned char* bgr24, long long time)
{
    Writer* w = static_cast<Writer*>(handle);
    if (!w || !w->sink || !bgr24) return E_POINTER;

    const DWORD bytes = (DWORD)w->width * (DWORD)w->height * 4;
    IMFMediaBuffer* buffer = nullptr;
    IMFSample* sample = nullptr;
    BYTE* data = nullptr;

    HRESULT hr = MFCreateMemoryBuffer(bytes, &buffer);
    if (SUCCEEDED(hr)) hr = buffer->Lock(&data, nullptr, nullptr);
    if (SUCCEEDED(hr))
    {
        for (int y = 0; y < w->height; y++)
        {
            const unsigned char* src = bgr24 + (size_t)y * w->width * 3;
            unsigned char* dst = data + (size_t)(w->height - 1 - y) * w->width * 4;
            for (int x = 0; x < w->width; x++)
            {
                dst[0] = src[0];
                dst[1] = src[1];
                dst[2] = src[2];
                dst[3] = 255;
                src += 3;
                dst += 4;
            }
        }
        buffer->Unlock();
        hr = buffer->SetCurrentLength(bytes);
    }
    if (SUCCEEDED(hr)) hr = MFCreateSample(&sample);
    if (SUCCEEDED(hr)) hr = sample->AddBuffer(buffer);
    if (SUCCEEDED(hr)) hr = sample->SetSampleTime(time);
    if (SUCCEEDED(hr)) hr = sample->SetSampleDuration(w->frameDuration);
    if (SUCCEEDED(hr)) hr = w->sink->WriteSample(w->stream, sample);

    Release(sample);
    Release(buffer);
    return hr;
}

// Finishes the file so that it can be played. Returns 0 if all is well.
MC_API long __cdecl mcrec_close(void* handle)
{
    Writer* w = static_cast<Writer*>(handle);
    if (!w) return E_POINTER;
    HRESULT hr = w->sink ? w->sink->Finalize() : S_OK;
    Release(w->sink);
    delete w;
    MFShutdown();
    return hr;
}

struct McProbe
{
    int width;
    int height;
    long long duration;      // 100-nanosecond units
    int frames;
    unsigned int topLeft;    // pixel colours as 0x00RRGGBB, read near the corners of the first picture
    unsigned int bottomLeft;
};

static unsigned int Pixel(const BYTE* top, LONG pitch, int x, int y)
{
    const BYTE* p = top + (LONGLONG)y * pitch + (LONGLONG)x * 4;
    return ((unsigned int)p[2] << 16) | ((unsigned int)p[1] << 8) | p[0];
}

// Reads a finished file back, to prove that it plays. Used by the automatic tests.
MC_API long __cdecl mcrec_probe(const wchar_t* path, McProbe* result)
{
    if (!path || !result) return E_POINTER;
    std::memset(result, 0, sizeof(*result));
    HRESULT hr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
    if (FAILED(hr)) return hr;

    IMFAttributes* attributes = nullptr;
    IMFSourceReader* reader = nullptr;
    IMFMediaType* type = nullptr;
    IMFMediaType* current = nullptr;

    hr = MFCreateAttributes(&attributes, 1);
    if (SUCCEEDED(hr)) hr = attributes->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, TRUE);
    if (SUCCEEDED(hr)) hr = MFCreateSourceReaderFromURL(path, attributes, &reader);
    if (SUCCEEDED(hr)) hr = MFCreateMediaType(&type);
    if (SUCCEEDED(hr)) hr = type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
    if (SUCCEEDED(hr)) hr = type->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
    if (SUCCEEDED(hr)) hr = reader->SetCurrentMediaType((DWORD)MF_SOURCE_READER_FIRST_VIDEO_STREAM, nullptr, type);
    if (SUCCEEDED(hr)) hr = reader->GetCurrentMediaType((DWORD)MF_SOURCE_READER_FIRST_VIDEO_STREAM, &current);

    UINT32 w = 0, h = 0;
    LONG stride = 0;
    if (SUCCEEDED(hr)) hr = MFGetAttributeSize(current, MF_MT_FRAME_SIZE, &w, &h);
    if (SUCCEEDED(hr))
    {
        UINT32 s = 0;
        if (SUCCEEDED(current->GetUINT32(MF_MT_DEFAULT_STRIDE, &s))) stride = (LONG)s;
        else hr = MFGetStrideForBitmapInfoHeader(MFVideoFormat_RGB32.Data1, w, &stride);
    }
    if (SUCCEEDED(hr))
    {
        result->width = (int)w;
        result->height = (int)h;
        PROPVARIANT value;
        PropVariantInit(&value);
        if (SUCCEEDED(reader->GetPresentationAttribute((DWORD)MF_SOURCE_READER_MEDIASOURCE, MF_PD_DURATION, &value)) &&
            value.vt == VT_UI8)
            result->duration = (long long)value.uhVal.QuadPart;
        PropVariantClear(&value);
    }

    while (SUCCEEDED(hr))
    {
        DWORD actual = 0, flags = 0;
        LONGLONG stamp = 0;
        IMFSample* sample = nullptr;
        hr = reader->ReadSample((DWORD)MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, &actual, &flags, &stamp, &sample);
        if (FAILED(hr)) break;
        if (flags & MF_SOURCE_READERF_ENDOFSTREAM) { Release(sample); break; }
        if (!sample) continue;

        if (result->frames == 0)
        {
            IMFMediaBuffer* buffer = nullptr;
            if (SUCCEEDED(sample->ConvertToContiguousBuffer(&buffer)))
            {
                IMF2DBuffer* flat = nullptr;
                BYTE* top = nullptr;
                LONG pitch = 0;
                BYTE* raw = nullptr;
                if (SUCCEEDED(buffer->QueryInterface(IID_PPV_ARGS(&flat))) && SUCCEEDED(flat->Lock2D(&top, &pitch)))
                {
                    result->topLeft = Pixel(top, pitch, 10, 10);
                    result->bottomLeft = Pixel(top, pitch, 10, (int)h - 11);
                    flat->Unlock2D();
                }
                else if (SUCCEEDED(buffer->Lock(&raw, nullptr, nullptr)))
                {
                    LONG pitch2 = stride < 0 ? -stride : stride;
                    const BYTE* first = stride < 0 ? raw + (size_t)(h - 1) * pitch2 : raw;
                    LONG signedPitch = stride < 0 ? -pitch2 : pitch2;
                    result->topLeft = Pixel(first, signedPitch, 10, 10);
                    result->bottomLeft = Pixel(first, signedPitch, 10, (int)h - 11);
                    buffer->Unlock();
                }
                Release(flat);
            }
            Release(buffer);
        }
        result->frames++;
        Release(sample);
    }

    Release(current);
    Release(type);
    Release(reader);
    Release(attributes);
    MFShutdown();
    return hr;
}
