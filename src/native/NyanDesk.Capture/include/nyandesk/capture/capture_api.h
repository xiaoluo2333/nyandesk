#pragma once

#include <cstdint>

// C ABI consumed by NyanDesk.Kernel.Windows (NativeCaptureLibrary.cs).
// Windows-only; built by build/native_build.ps1. Pending Windows verification.

#if defined(_WIN32)
#define NYANDESK_CAPTURE_API __declspec(dllexport)
#else
#define NYANDESK_CAPTURE_API
#endif

extern "C" {

/// <summary>Unified display record marshalled to C# (wchar_t UTF-16 on Windows).</summary>
struct NyandeskDisplayRecord {
    std::uint32_t index;
    std::int32_t width;
    std::int32_t height;
    std::int32_t left;
    std::int32_t top;
    std::int32_t primary;
    wchar_t adapter_name[128];
    wchar_t output_name[64];
};

/// <summary>Status codes shared with CaptureFailureReason.</summary>
enum NyandeskCaptureStatus : std::int32_t {
    NYANDESK_CAPTURE_OK = 0,
    NYANDESK_CAPTURE_NO_DISPLAYS = 1,
    NYANDESK_CAPTURE_INVALID_DISPLAY = 2,
    NYANDESK_CAPTURE_TIMEOUT = 3,
    NYANDESK_CAPTURE_ACCESS_LOST = 4,
    NYANDESK_CAPTURE_UNSUPPORTED = 5,
    NYANDESK_CAPTURE_DEVICE_ERROR = 6,
};

/// <summary>Enumerates displays into records (up to capacity) and returns the total count.</summary>
NYANDESK_CAPTURE_API std::int32_t nyandesk_capture_enumerate(
    NyandeskDisplayRecord* records,
    std::int32_t capacity,
    std::int32_t* count);

/// <summary>Captures one BGRA frame; the caller releases data via nyandesk_capture_free.</summary>
NYANDESK_CAPTURE_API std::int32_t nyandesk_capture_frame(
    std::uint32_t display_index,
    std::uint8_t** data,
    std::uint32_t* width,
    std::uint32_t* height,
    std::uint32_t* stride,
    std::uint32_t* byte_count);

/// <summary>Frees a frame buffer allocated by nyandesk_capture_frame.</summary>
NYANDESK_CAPTURE_API void nyandesk_capture_free(std::uint8_t* data);

/// <summary>Stable English status text for diagnostics.</summary>
NYANDESK_CAPTURE_API const wchar_t* nyandesk_capture_status_text(std::int32_t status);

}  // extern "C"
