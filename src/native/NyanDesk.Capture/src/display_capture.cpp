#include "nyandesk/capture/display_capture.h"

#include <windows.h>

#include <d3d11.h>
#include <dxgi1_2.h>
#include <wrl/client.h>

#include <cstring>
#include <string>
#include <utility>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace nyandesk::capture {
namespace {

class DpiAwareScope {
public:
    DpiAwareScope() {
        previous_ = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    }

    ~DpiAwareScope() {
        if (previous_ != nullptr) {
            SetThreadDpiAwarenessContext(previous_);
        }
    }

    DpiAwareScope(const DpiAwareScope&) = delete;
    DpiAwareScope& operator=(const DpiAwareScope&) = delete;

private:
    DPI_AWARENESS_CONTEXT previous_ = nullptr;
};

class ComInitializer {
public:
    ComInitializer() {
        const HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        initialized_ = SUCCEEDED(hr);
        // RPC_E_CHANGED_MODE is acceptable: COM is already initialized on this thread.
    }

    ~ComInitializer() {
        if (initialized_) {
            CoUninitialize();
        }
    }

    ComInitializer(const ComInitializer&) = delete;
    ComInitializer& operator=(const ComInitializer&) = delete;

private:
    bool initialized_ = false;
};

struct OutputTarget {
    ComPtr<IDXGIAdapter1> adapter;
    ComPtr<IDXGIOutput> output;
    DXGI_OUTPUT_DESC description{};
    std::wstring adapter_name;
};

std::vector<OutputTarget> CollectOutputs() {
    std::vector<OutputTarget> targets;

    ComPtr<IDXGIFactory1> factory;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) {
        return targets;
    }

    for (UINT adapter_index = 0;; ++adapter_index) {
        ComPtr<IDXGIAdapter1> adapter;
        if (factory->EnumAdapters1(adapter_index, &adapter) == DXGI_ERROR_NOT_FOUND) {
            break;
        }

        DXGI_ADAPTER_DESC1 adapter_description{};
        if (FAILED(adapter->GetDesc1(&adapter_description))) {
            continue;
        }

        for (UINT output_index = 0;; ++output_index) {
            ComPtr<IDXGIOutput> output;
            if (adapter->EnumOutputs(output_index, &output) == DXGI_ERROR_NOT_FOUND) {
                break;
            }

            DXGI_OUTPUT_DESC description{};
            if (FAILED(output->GetDesc(&description)) || !description.AttachedToDesktop) {
                continue;
            }

            OutputTarget target;
            target.adapter = adapter;
            target.output = std::move(output);
            target.description = description;
            target.adapter_name = adapter_description.Description;
            targets.push_back(std::move(target));
        }
    }

    return targets;
}

bool IsPrimary(const DXGI_OUTPUT_DESC& description) {
    MONITORINFO info{};
    info.cbSize = sizeof(info);
    if (!GetMonitorInfoW(description.Monitor, &info)) {
        return false;
    }

    return (info.dwFlags & MONITORINFOF_PRIMARY) != 0;
}

CaptureStatus MapHResult(HRESULT hr) {
    switch (hr) {
        case DXGI_ERROR_ACCESS_LOST:
            return CaptureStatus::AccessLost;
        case DXGI_ERROR_UNSUPPORTED:
        case E_NOTIMPL:
            return CaptureStatus::Unsupported;
        case DXGI_ERROR_WAIT_TIMEOUT:
            return CaptureStatus::Timeout;
        case E_ACCESSDENIED:
            return CaptureStatus::Unsupported;
        default:
            return CaptureStatus::DeviceError;
    }
}

}  // namespace

std::vector<DisplayInfo> EnumerateDisplays() {
    const DpiAwareScope dpi;
    (void)dpi;
    const ComInitializer com;
    (void)com;
    const std::vector<OutputTarget> targets = CollectOutputs();

    std::vector<DisplayInfo> displays;
    displays.reserve(targets.size());
    for (std::size_t index = 0; index < targets.size(); ++index) {
        const OutputTarget& target = targets[index];
        const RECT& rect = target.description.DesktopCoordinates;
        displays.push_back(DisplayInfo{
            static_cast<std::uint32_t>(index),
            target.adapter_name,
            std::wstring(target.description.DeviceName),
            rect.right - rect.left,
            rect.bottom - rect.top,
            rect.left,
            rect.top,
            IsPrimary(target.description),
        });
    }

    return displays;
}

CaptureStatus CaptureFrame(std::uint32_t display_index, Frame& frame) {
    frame = Frame{};

    const DpiAwareScope dpi;
    (void)dpi;
    const ComInitializer com;
    (void)com;
    const std::vector<OutputTarget> targets = CollectOutputs();
    if (targets.empty()) {
        return CaptureStatus::NoDisplays;
    }

    if (display_index >= targets.size()) {
        return CaptureStatus::InvalidDisplay;
    }

    const OutputTarget& target = targets[display_index];
    ComPtr<IDXGIOutput1> output1;
    if (FAILED(target.output.As(&output1))) {
        return CaptureStatus::Unsupported;
    }

    UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT;
    const D3D_FEATURE_LEVEL levels[] = {
        D3D_FEATURE_LEVEL_11_1,
        D3D_FEATURE_LEVEL_11_0,
        D3D_FEATURE_LEVEL_10_1,
        D3D_FEATURE_LEVEL_10_0,
    };

    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    D3D_FEATURE_LEVEL feature_level = D3D_FEATURE_LEVEL_11_0;
    HRESULT hr = D3D11CreateDevice(
        target.adapter.Get(),
        D3D_DRIVER_TYPE_UNKNOWN,
        nullptr,
        flags,
        levels,
        ARRAYSIZE(levels),
        D3D11_SDK_VERSION,
        &device,
        &feature_level,
        &context);
    if (FAILED(hr)) {
        return MapHResult(hr);
    }

    ComPtr<IDXGIOutputDuplication> duplication;
    hr = output1->DuplicateOutput(device.Get(), &duplication);
    if (FAILED(hr)) {
        return MapHResult(hr);
    }

    DXGI_OUTDUPL_FRAME_INFO frame_info{};
    ComPtr<IDXGIResource> resource;
    hr = duplication->AcquireNextFrame(1000, &frame_info, &resource);
    if (FAILED(hr)) {
        return MapHResult(hr);
    }

    ComPtr<ID3D11Texture2D> texture;
    hr = resource.As(&texture);
    if (FAILED(hr)) {
        duplication->ReleaseFrame();
        return CaptureStatus::DeviceError;
    }

    D3D11_TEXTURE2D_DESC description{};
    texture->GetDesc(&description);

    D3D11_TEXTURE2D_DESC staging_description = description;
    staging_description.Usage = D3D11_USAGE_STAGING;
    staging_description.BindFlags = 0;
    staging_description.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    staging_description.MiscFlags = 0;

    ComPtr<ID3D11Texture2D> staging;
    hr = device->CreateTexture2D(&staging_description, nullptr, &staging);
    if (FAILED(hr)) {
        duplication->ReleaseFrame();
        return CaptureStatus::DeviceError;
    }

    context->CopyResource(staging.Get(), texture.Get());

    D3D11_MAPPED_SUBRESOURCE mapped{};
    hr = context->Map(staging.Get(), 0, D3D11_MAP_READ, 0, &mapped);
    if (FAILED(hr)) {
        duplication->ReleaseFrame();
        return CaptureStatus::DeviceError;
    }

    const std::uint32_t stride = description.Width * 4;
    frame.width = description.Width;
    frame.height = description.Height;
    frame.stride = stride;
    frame.bgra.resize(static_cast<std::size_t>(stride) * description.Height);

    const auto* source = static_cast<const std::uint8_t*>(mapped.pData);
    for (UINT row = 0; row < description.Height; ++row) {
        std::memcpy(
            frame.bgra.data() + static_cast<std::size_t>(row) * stride,
            source + static_cast<std::size_t>(row) * mapped.RowPitch,
            stride);
    }

    context->Unmap(staging.Get(), 0);
    duplication->ReleaseFrame();
    return CaptureStatus::Ok;
}

const wchar_t* StatusText(CaptureStatus status) {
    switch (status) {
        case CaptureStatus::Ok:
            return L"ok";
        case CaptureStatus::NoDisplays:
            return L"no_displays";
        case CaptureStatus::InvalidDisplay:
            return L"invalid_display";
        case CaptureStatus::Timeout:
            return L"timeout";
        case CaptureStatus::AccessLost:
            return L"access_lost";
        case CaptureStatus::Unsupported:
            return L"unsupported";
        case CaptureStatus::DeviceError:
            return L"device_error";
    }

    return L"unknown";
}

}  // namespace nyandesk::capture
