#!/bin/bash
# Builds both DLLs on Linux with: apt install mingw-w64 nasm make. Run it in this folder.
set -e
x86_64-w64-mingw32-gcc -O2 -Wall -Wextra -shared -o avgstef_native.dll avgstef_native.c \
  -ladvapi32 -ld3d11 -ldxgi -ld3dcompiler_47 -luser32 -lole32 -static -static-libgcc -s
[ "$1" = native ] && exit

tag=n7.1.6
work=$(mktemp -d)
curl -sL "https://github.com/FFmpeg/FFmpeg/archive/refs/tags/$tag.tar.gz" | tar xz -C "$work"
mkdir "$work/build" && cd "$work/build"
"../FFmpeg-$tag/configure" --prefix="$work/out" --enable-cross-compile --target-os=mingw32 --arch=x86_64 \
  --cross-prefix=x86_64-w64-mingw32- --pkg-config=false --disable-everything --disable-programs --disable-doc \
  --disable-network --disable-autodetect --disable-avdevice --disable-avfilter --disable-swresample --disable-postproc \
  --enable-small --disable-debug --enable-static --disable-shared --enable-w32threads \
  --enable-decoder=h264,hevc,vp9,vp8,av1,mpeg4 --enable-demuxer=mov,matroska \
  --enable-parser=h264,hevc,vp9,vp8,av1,mpeg4video \
  --enable-bsf=h264_mp4toannexb,hevc_mp4toannexb,vp9_superframe_split --enable-protocol=file --enable-swscale
make -j"$(nproc)" install
cd "$OLDPWD"
x86_64-w64-mingw32-gcc -O2 -shared -o avgstef_video.dll avgstef_video.c -I"$work/out/include" -L"$work/out/lib" \
  -lavformat -lavcodec -lswscale -lavutil -lbcrypt -lole32 -luser32 -static -static-libgcc -Wl,--gc-sections -s
