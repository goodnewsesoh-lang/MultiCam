// Command-line check of the recorder: records red-over-blue pictures, then reads the file back.
#include <windows.h>
#include <cstdio>
#include <vector>
#include <string>

extern "C" {
    int __cdecl mcrec_available();
    void* __cdecl mcrec_open(const wchar_t*, int, int, int, int, long*);
    long __cdecl mcrec_write(void*, const unsigned char*, long long);
    long __cdecl mcrec_close(void*);
    struct McProbe { int width, height; long long duration; int frames; unsigned int topLeft, bottomLeft; };
    long __cdecl mcrec_probe(const wchar_t*, McProbe*);
}

int wmain(int argc, wchar_t** argv)
{
    const int W = 640, H = 480, FPS = 25;
    std::printf("encoder available: %d\n", mcrec_available());
    const wchar_t* path = argc > 1 ? argv[1] : L"mcrec-test.mp4";
    long error = 0;
    void* writer = mcrec_open(path, W, H, FPS, 1500000, &error);
    if (!writer) { std::printf("open failed: 0x%08lx\n", error); return 1; }

    std::vector<unsigned char> image(W * H * 3);
    for (int frame = 0; frame < FPS * 4; frame++)
    {
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                unsigned char* p = &image[(y * W + x) * 3];   // blue, green, red
                bool top = y < H / 2;
                p[0] = top ? 0 : 220;
                p[1] = 0;
                p[2] = top ? 220 : 0;
            }
        long hr = mcrec_write(writer, image.data(), (long long)frame * 10000000 / FPS);
        if (hr) { std::printf("write failed: 0x%08lx\n", hr); return 1; }
    }
    long hr = mcrec_close(writer);
    if (hr) { std::printf("close failed: 0x%08lx\n", hr); return 1; }

    McProbe probe;
    hr = mcrec_probe(path, &probe);
    std::printf("probe: hr=0x%08lx %dx%d duration=%lld frames=%d top=%06x bottom=%06x\n",
                hr, probe.width, probe.height, probe.duration, probe.frames, probe.topLeft, probe.bottomLeft);
    bool topRed = ((probe.topLeft >> 16) & 255) > 150 && (probe.topLeft & 255) < 100;
    bool bottomBlue = (probe.bottomLeft & 255) > 150 && ((probe.bottomLeft >> 16) & 255) < 100;
    if (hr || probe.frames < FPS * 3 || !topRed || !bottomBlue) { std::printf("FAILED\n"); return 1; }
    std::printf("RECORDER OK\n");
    return 0;
}
