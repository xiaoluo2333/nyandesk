#include "nyandesk/capture/display_capture.h"

#include <windows.h>

#include <cstdint>
#include <cwchar>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <string>

namespace {

void PrintUsage() {
    std::wcout << L"NyanDesk.CaptureProbe\n"
               << L"  --list                          Enumerate desktop outputs\n"
               << L"  --capture <index> <file.bmp>    Capture one BGRA frame to a BMP file\n";
}

bool WriteBmp(const std::filesystem::path& path, const nyandesk::capture::Frame& frame) {
    BITMAPFILEHEADER file_header{};
    BITMAPINFOHEADER info_header{};
    const std::uint32_t image_size = frame.stride * frame.height;

    file_header.bfType = 0x4D42;
    file_header.bfOffBits = sizeof(BITMAPFILEHEADER) + sizeof(BITMAPINFOHEADER);
    file_header.bfSize = file_header.bfOffBits + image_size;

    info_header.biSize = sizeof(BITMAPINFOHEADER);
    info_header.biWidth = static_cast<LONG>(frame.width);
    info_header.biHeight = static_cast<LONG>(frame.height);
    info_header.biPlanes = 1;
    info_header.biBitCount = 32;
    info_header.biCompression = BI_RGB;
    info_header.biSizeImage = image_size;

    std::ofstream output(path, std::ios::binary);
    if (!output) {
        return false;
    }

    output.write(reinterpret_cast<const char*>(&file_header), sizeof(file_header));
    output.write(reinterpret_cast<const char*>(&info_header), sizeof(info_header));

    // BMP uses a bottom-up row order for positive heights.
    for (std::uint32_t row = frame.height; row > 0; --row) {
        const std::uint8_t* source =
            frame.bgra.data() + static_cast<std::size_t>(row - 1) * frame.stride;
        output.write(reinterpret_cast<const char*>(source), frame.stride);
    }

    return output.good();
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    using nyandesk::capture::CaptureFrame;
    using nyandesk::capture::CaptureStatus;
    using nyandesk::capture::EnumerateDisplays;
    using nyandesk::capture::Frame;
    using nyandesk::capture::StatusText;

    if (argc < 2 || wcscmp(argv[1], L"--list") == 0) {
        const auto displays = EnumerateDisplays();
        if (displays.empty()) {
            std::wcout << L"status=no_displays\n";
            return 1;
        }

        for (const auto& display : displays) {
            std::wcout << L"display=" << display.index
                       << L" adapter=\"" << display.device_name << L"\""
                       << L" output=" << display.output_name
                       << L" size=" << display.width << L"x" << display.height
                       << L" position=" << display.left << L"," << display.top
                       << L" primary=" << (display.primary ? L"true" : L"false")
                       << L"\n";
        }

        return 0;
    }

    if (wcscmp(argv[1], L"--capture") == 0) {
        if (argc < 4) {
            PrintUsage();
            return 2;
        }

        std::uint32_t index = 0;
        try {
            index = static_cast<std::uint32_t>(std::stoul(argv[2]));
        } catch (const std::exception&) {
            std::wcerr << L"invalid display index\n";
            return 2;
        }

        Frame frame;
        const CaptureStatus status = CaptureFrame(index, frame);
        std::wcout << L"status=" << StatusText(status) << L"\n";
        if (status != CaptureStatus::Ok) {
            return 3;
        }

        const std::filesystem::path output_path(argv[3]);
        if (!WriteBmp(output_path, frame)) {
            std::wcerr << L"failed to write " << output_path.wstring() << L"\n";
            return 4;
        }

        std::wcout << L"frame=" << frame.width << L"x" << frame.height
                   << L" stride=" << frame.stride
                   << L" bytes=" << frame.bgra.size()
                   << L" file=\"" << output_path.wstring() << L"\"\n";
        return 0;
    }

    PrintUsage();
    return 2;
}
