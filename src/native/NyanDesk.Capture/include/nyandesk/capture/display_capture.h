#pragma once

#include <cstdint>
#include <string>
#include <vector>

#if defined(_WIN32)
#define NYANDESK_CAPTURE_EXPORT __declspec(dllexport)
#else
#define NYANDESK_CAPTURE_EXPORT
#endif

namespace nyandesk::capture {

/// <summary>A desktop output that can be captured.</summary>
struct DisplayInfo {
    std::uint32_t index;
    std::wstring device_name;
    std::wstring output_name;
    std::int32_t width;
    std::int32_t height;
    std::int32_t left;
    std::int32_t top;
    bool primary;
};

/// <summary>Result of a capture attempt. Failures are explicit, never faked.</summary>
enum class CaptureStatus {
    Ok,
    NoDisplays,
    InvalidDisplay,
    Timeout,
    AccessLost,
    Unsupported,
    DeviceError,
};

/// <summary>One BGRA8 desktop frame, top-down, tightly packed.</summary>
struct Frame {
    std::uint32_t width = 0;
    std::uint32_t height = 0;
    std::uint32_t stride = 0;
    std::vector<std::uint8_t> bgra;
};

/// <summary>Enumerates attached desktop outputs in DXGI adapter order.</summary>
NYANDESK_CAPTURE_EXPORT std::vector<DisplayInfo> EnumerateDisplays();

/// <summary>Captures one frame from the given display using DXGI Desktop Duplication.</summary>
NYANDESK_CAPTURE_EXPORT CaptureStatus CaptureFrame(std::uint32_t display_index, Frame& frame);

/// <summary>Stable English status text for diagnostics.</summary>
NYANDESK_CAPTURE_EXPORT const wchar_t* StatusText(CaptureStatus status);

}  // namespace nyandesk::capture
