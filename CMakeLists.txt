cmake_minimum_required(VERSION 3.28)

#set(CMAKE_C_COMPILER "c")
#set(CMAKE_CXX_COMPILER "c++")

set(CMAKE_CXX_STANDARD 17)

include_directories(include)
# set(CMAKE_MODULE_PATH "${CMAKE_SOURCE_DIR}/include/JWCEssentials/" ${CMAKE_MODULE_PATH})


add_definitions(-DBUILD_JWCESSENTIALS)

# message(STATUS "${CMAKE_MODULE_PATH}")

project(JWCEssentials)
include(CTest)

include( "${CMAKE_SOURCE_DIR}/include/JWCEssentials/JWCEssentials.cmake")

add_executable(split_arg src/Utils/split_arg.cpp)

if ("${CMAKE_SYSTEM_NAME}" STREQUAL "Windows")
    add_library(JWCEssentials SHARED
            include/JWCEssentials/JWCEssentials.h
            include/JWCEssentials/utf8_string_struct.h
            include/JWCEssentials/struct_array_struct.h
            include/JWCEssentials/Escapes.h
            include/JWCEssentials/Paths.h
            include/JWCEssentials/BufferHelper.h
            include/JWCEssentials/Terminal.h

            src/JWCEssentials.cpp
            src/utf8_string_struct.cpp
            src/struct_array_struct.cpp
            src/Paths.cpp
            src/Escapes.cpp
            src/feffect.cpp
            src/BufferHelper.cpp

            src/Platform_Windows/Terminal_Windows.cpp
            src/Platform_Windows/Paths_Windows.cpp
            include/JWCEssentials/feffect.h

            include/JWCEssentials/TLS.h
            src/TLS.cpp

            include/JWCEssentials/ErrorSystem.h
            src/ErrorSystem.cpp

            src/Platform_Windows/TLS_Windows.h
            src/Platform_Windows/TLS_Windows.cpp
    )

elseif ("${CMAKE_SYSTEM_NAME}" STREQUAL "Linux")
    add_library(JWCEssentials SHARED
            include/JWCEssentials/JWCEssentials.h
            include/JWCEssentials/utf8_string_struct.h
            include/JWCEssentials/struct_array_struct.h
            include/JWCEssentials/Escapes.h
            include/JWCEssentials/Paths.h
            include/JWCEssentials/BufferHelper.h
            include/JWCEssentials/Terminal.h

            src/JWCEssentials.cpp
            src/utf8_string_struct.cpp
            src/struct_array_struct.cpp
            src/Paths.cpp
            src/Escapes.cpp
            src/feffect.cpp
            src/BufferHelper.cpp

            src/Platform_Linux/Terminal_Linux.cpp
            src/Platform_Linux/Paths_Linux.cpp

            include/JWCEssentials/feffect.h

            include/JWCEssentials/TLS.h
            src/TLS.cpp

            include/JWCEssentials/ErrorSystem.h
            src/ErrorSystem.cpp

            src/Platform_Linux/TLS_Linux.h
            src/Platform_Linux/TLS_Linux.cpp
    )
endif()

#this only need to run once per cmake for linking preferably the main target
#  later binary discovery is handled at the runtime level
newage_configure_native_paths(JWCEssentials)

add_subdirectory(src/newage_shell_touch)

include( "${CMAKE_SOURCE_DIR}/src/Random/Random.cmake")

include( "${CMAKE_SOURCE_DIR}/src/Hasher/Hasher.cmake")

Hasheradd_sources(JWCEssentials)

Random_add_sources(JWCEssentials)

add_subdirectory(src/FromSMHasher)

#get_target_property(OUTPUT_DIR JWCEssentials OUTPUT_DIRECTORY)
#link_directories( ${OUTPUT_DIR})

add_executable(jwcessentials_test src/Test/test.cpp src/Test/test.h)
set_target_properties(jwcessentials_test PROPERTIES OUTPUT_NAME test)
target_link_libraries(jwcessentials_test PUBLIC JWCEssentials)

add_executable(feffect src/Utils/feffect.cpp)
add_executable(rand_identifier src/Utils/rand_identifier.cpp)

target_link_libraries(feffect PUBLIC JWCEssentials)
target_link_libraries(rand_identifier PUBLIC JWCEssentials)

target_link_libraries(JWCEssentials PUBLIC FromSMHasher)

shuttle(split_arg bin)
shuttle(JWCEssentials lib)
shuttle(feffect bin)
shuttle(rand_identifier bin)
register_native_test(NAME jwcessentials_smoke TARGET jwcessentials_test LABELS smoke TIMEOUT 30)
