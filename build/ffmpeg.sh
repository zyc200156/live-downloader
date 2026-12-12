#!/usr/bin/env bash
# Build from the verified upstream source folder using MSYS2/MinGW-w64 on Windows x64.
set -euo pipefail
test "$(cat RELEASE)" = '9.1'
export LC_ALL=C
./configure \
  --target-os=mingw32 --arch=x86_64 --cc=gcc --disable-autodetect \
  --disable-doc --disable-debug --disable-ffplay --disable-everything \
  --disable-shared --enable-static --extra-ldflags=-static --enable-schannel \
  --enable-protocol=file,pipe,http,https,tcp,tls \
  --enable-demuxer=hls,mpegts,mpegtsraw,flv,mov,matroska,aac,mp3,ogg,wav,h264,hevc \
  --enable-muxer=matroska,mp4,mov,mpegts,flv,hls,null,framemd5,framehash,md5,hash,s16le,rawvideo \
  --enable-parser=h264,hevc,av1,vp8,vp9,opus,aac,aac_latm,ac3,mpegaudio,mpeg4video,mpegvideo,vorbis \
  --enable-bsf=aac_adtstoasc,extract_extradata,h264_mp4toannexb,hevc_mp4toannexb,h264_metadata,hevc_metadata,vp9_superframe \
  --enable-decoder=h264,hevc,vp8,vp9,opus,aac,aac_latm,mp3,mp2,ac3,eac3,vorbis,mpeg4,mpeg2video,pcm_s16le,wrapped_avframe,rawvideo \
  --enable-encoder=mpeg4,mpeg2video,aac,pcm_s16le,wrapped_avframe,rawvideo \
  --enable-indev=lavfi \
  --enable-filter=color,sine,testsrc2,aresample,scale,format,aformat,null,anull,trim,atrim,concat,setpts,asetpts
make -j"${JOBS:-4}" ffmpeg.exe ffprobe.exe
./ffmpeg.exe -hide_banner -version
./ffprobe.exe -hide_banner -version
