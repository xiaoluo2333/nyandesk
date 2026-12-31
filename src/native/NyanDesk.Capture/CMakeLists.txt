add_library(NyanDesk.Capture SHARED
    src/display_capture.cpp
    src/capture_api.cpp)

target_include_directories(NyanDesk.Capture
    PUBLIC
        ${CMAKE_CURRENT_SOURCE_DIR}/include)

target_compile_definitions(NyanDesk.Capture
    PUBLIC
        UNICODE
        _UNICODE
        WIN32_LEAN_AND_MEAN
        NOMINMAX
        _WIN32_WINNT=0x0A00)

if(MSVC)
    target_compile_options(NyanDesk.Capture PRIVATE /W4 /WX /permissive- /EHsc /utf-8)
endif()

target_link_libraries(NyanDesk.Capture
    PUBLIC
        d3d11
        dxgi
        ole32)

add_executable(NyanDesk.CaptureProbe
    cli/main.cpp)

target_link_libraries(NyanDesk.CaptureProbe
    PRIVATE
        NyanDesk.Capture)

if(MSVC)
    target_compile_options(NyanDesk.CaptureProbe PRIVATE /W4 /WX /permissive- /EHsc /utf-8)
endif()

set_property(DIRECTORY PROPERTY VS_STARTUP_PROJECT NyanDesk.CaptureProbe)
