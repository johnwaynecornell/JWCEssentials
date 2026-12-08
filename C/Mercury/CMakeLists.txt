cmake_minimum_required(VERSION 3.20)
project(Mercury)
include(CTest)

set(CMAKE_CXX_STANDARD 14)

include( "$ENV{NewAge}/include/JWCEssentials/JWCEssentials.cmake")

add_library(Mercury SHARED Mercury.c MercuryCPU.c MercuryStrings.c)
target_compile_definitions(Mercury PRIVATE BUILD_MERCURY)

newage_configure_native_paths(Mercury)

add_executable(mercury_demo test.cpp)
set_target_properties(mercury_demo PROPERTIES OUTPUT_NAME test)
target_link_libraries(mercury_demo Mercury)

add_executable(test_shift test_shift.c)
target_link_libraries(test_shift Mercury)

add_executable(test_strings test_strings.c)
target_link_libraries(test_strings Mercury)

shuttle(Mercury lib)
foreach(regression IN ITEMS test_shift test_strings)
    if(MSVC)
        target_compile_options(${regression} PRIVATE /UNDEBUG)
    else()
        target_compile_options(${regression} PRIVATE -UNDEBUG)
    endif()
    register_native_test(NAME "mercury_${regression}" TARGET "${regression}" LABELS unit mercury TIMEOUT 30)
endforeach()
