#include "nyandesk/capture/capture_api.h"

#include "nyandesk/capture/display_capture.h"

#include <algorithm>
#include <cwchar>

namespace {

std::int32_t MapStatus(nyandesk::capture::CaptureStatus status) {
    using nyandesk::capture::CaptureStatus;
    switch (status) {
        case CaptureStatus::Ok:
            return NYANDESK_CAPTURE_OK;
        case CaptureStatus::NoDisplays:
            return NYANDESK_CAPTURE_NO_DISPLAYS;
        case CaptureStatus::InvalidDisplay:
            return NYANDESK_CAPTURE_INVALID_DISPLAY;
        case CaptureStatus::Timeout:
            return NYANDESK_CAPTURE_TIMEOUT;
        case CaptureStatus::AccessLost:
            return NYANDESK_CAPTURE_ACCESS_LOST;
        case CaptureStatus::Unsupported:
            return NYANDESK_CAPTURE_UNSUPPORTED;
        case CaptureStatus::DeviceError:
            return NYANDESK_CAPTURE_DEVICE_ERROR;
    }

    return NYANDESK_CAPTURE_DEVICE_ERROR;
}

void CopyWide(wchar_t* destination, std::size_t capacity, const std::wstring& source) {
    if (capacity == 0) {
        return;
    }

    const std::size_t length = std::min(source.size(), capacity - 1);
    std::wmemcpy(destination, source.data(), length);
    destination[length] = L'\0';
}

}  // namespace

extern "C" {

std::int32_t nyandesk_capture_enumerate(
    NyandeskDisplayRecord* records,
    std::int32_t capacity,
    std::int32_t* count) {
    if (count == nullptr) {
        return NYANDESK_CAPTURE_DEVICE_ERROR;
    }

    const std::vector<nyandesk::capture::DisplayInfo> displays = nyandesk::capture::EnumerateDisplays();
    *count = static_cast<std::int32_t>(displays.size());
    if (displays.empty()) {
        return NYANDESK_CAPTURE_NO_DISPLAYS;
    }

    if (records != nullptr && capacity > 0) {
        const std::int32_t limit = std::min<std::int32_t>(capacity, *count);
        for (std::int32_t i = 0; i < limit; ++i) {
            const nyandesk::capture::DisplayInfo& source = displays[static_cast<std::size_t>(i)];
            NyandeskDisplayRecord& target = records[i];
            target.index = source.index;
            target.width = source.width;
            target.height = source.height;
            target.left = source.left;
            target.top = source.top;
            target.primary = source.primary ? 1 : 0;
            CopyWide(target.adapter_name, sizeof(target.adapter_name) / sizeof(target.adapter_name[0]), source.device_name);
            CopyWide(target.output_name, sizeof(target.output_name) / sizeof(target.output_name[0]), source.output_name);
        }
    }

    return NYANDESK_CAPTURE_OK;
}

std::int32_t nyandesk_capture_frame(
    std::uint32_t display_index,
    std::uint8_t** data,
    std::uint32_t* width,
    std::uint32_t* height,
    std::uint32_t* stride,
    std::uint32_t* byte_count) {
    if (data == nullptr || width == nullptr || height == nullptr || stride == nullptr || byte_count == nullptr) {
        return NYANDESK_CAPTURE_DEVICE_ERROR;
    }

    *data = nullptr;
    *width = 0;
    *height = 0;
    *stride = 0;
    *byte_count = 0;

    nyandesk::capture::Frame frame;
    const nyandesk::capture::CaptureStatus status = nyandesk::capture::CaptureFrame(display_index, frame);
    if (status != nyandesk::capture::CaptureStatus::Ok) {
        return MapStatus(status);
    }

    if (frame.bgra.empty()) {
        return NYANDESK_CAPTURE_DEVICE_ERROR;
    }

    auto* buffer = new std::uint8_t[frame.bgra.size()];
    std::copy(frame.bgra.begin(), frame.bgra.end(), buffer);
    *data = buffer;
    *width = frame.width;
    *height = frame.height;
    *stride = frame.stride;
    *byte_count = static_cast<std::uint32_t>(frame.bgra.size());
    return NYANDESK_CAPTURE_OK;
}

void nyandesk_capture_free(std::uint8_t* data) {
    delete[] data;
}

const wchar_t* nyandesk_capture_status_text(std::int32_t status) {
    using nyandesk::capture::CaptureStatus;
    switch (status) {
        case NYANDESK_CAPTURE_OK:
            return nyandesk::capture::StatusText(CaptureStatus::Ok);
        case NYANDESK_CAPTURE_NO_DISPLAYS:
            return nyandesk::capture::StatusText(CaptureStatus::NoDisplays);
        case NYANDESK_CAPTURE_INVALID_DISPLAY:
            return nyandesk::capture::StatusText(CaptureStatus::InvalidDisplay);
        case NYANDESK_CAPTURE_TIMEOUT:
            return nyandesk::capture::StatusText(CaptureStatus::Timeout);
        case NYANDESK_CAPTURE_ACCESS_LOST:
            return nyandesk::capture::StatusText(CaptureStatus::AccessLost);
        case NYANDESK_CAPTURE_UNSUPPORTED:
            return nyandesk::capture::StatusText(CaptureStatus::Unsupported);
        default:
            return nyandesk::capture::StatusText(CaptureStatus::DeviceError);
    }
}

}  // extern "C"
