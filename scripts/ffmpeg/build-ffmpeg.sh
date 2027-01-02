#!/usr/bin/env bash
# Cross-builds PulseCast's LGPL FFmpeg for Windows x64 on Ubuntu.
# Usage: build-ffmpeg.sh OUTPUT_DIR [SOURCE_DIR]
# Every pinned input is downloaded into the source archive first, and the build only reads
# from that archive. Pass SOURCE_DIR (an unpacked source archive) to rebuild offline.
# Outputs: ffmpeg-<build>-win64.zip, ffmpeg-<build>-sources.tar, SHA256SUMS.txt.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
out="$(realpath -m "${1:?usage: build-ffmpeg.sh OUTPUT_DIR [SOURCE_DIR]}")"
given="${2:-}"
host=x86_64-w64-mingw32
jobs="$(nproc)"

if [ -n "$given" ]; then
  given="$(realpath "$given")"
  manifest="$given/ffmpeg-components.json"
  notices="$given/notices"
else
  notices="$here/../../src/PulseCast.Core/Licenses"
  manifest="$notices/ffmpeg-components.json"
fi
build="$(jq -r .build "$manifest")"

mkdir -p "$out"
work="$(mktemp -d)"
trap 'status=$?; if [ $status -ne 0 ] && [ -f "$work/src/ffmpeg/ffbuild/config.log" ]; then tail -n 80 "$work/src/ffmpeg/ffbuild/config.log"; fi; rm -rf "$work"' EXIT
srcname="ffmpeg-$build-sources"
archive="$work/$srcname"
prefix="$work/prefix"
mkdir -p "$archive/inputs" "$archive/notices" "$work/src" "$work/bin" "$prefix/include" "$prefix/lib/pkgconfig"

# 1. Archive every pinned input, then build only from the archived copies.
cp "$manifest" "$archive/ffmpeg-components.json"
cp "$here/build-ffmpeg.sh" "$archive/build-ffmpeg.sh"
jq -r '.components[] | [.id, .file, .url, .sha256, .notice] | @tsv' "$manifest" > "$work/inputs.tsv"
while IFS=$'\t' read -r id file url sha notice; do
  target="$archive/inputs/$file"
  if [ -n "$given" ]; then
    cp "$given/inputs/$file" "$target"
  else
    curl --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --retry 4 --output "$target" "$url"
  fi
  echo "$sha  $target" | sha256sum --check --strict
  cp "$notices/$notice" "$archive/notices/$notice"
  mkdir "$work/src/$id"
  tar -xf "$target" -C "$work/src/$id" --strip-components=1
done < "$work/inputs.tsv"

# 2. Dependencies.
export PKG_CONFIG_LIBDIR="$prefix/lib/pkgconfig"
unset PKG_CONFIG_PATH || true
cat > "$work/toolchain.cmake" <<EOF
set(CMAKE_SYSTEM_NAME Windows)
set(CMAKE_SYSTEM_PROCESSOR x86_64)
set(CMAKE_C_COMPILER $host-gcc)
set(CMAKE_CXX_COMPILER $host-g++)
set(CMAKE_RC_COMPILER $host-windres)
set(CMAKE_FIND_ROOT_PATH $prefix /usr/$host)
set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_PACKAGE ONLY)
EOF
cm() {
  cmake -S . -B _build -DCMAKE_TOOLCHAIN_FILE="$work/toolchain.cmake" -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_INSTALL_PREFIX="$prefix" -DCMAKE_INSTALL_LIBDIR=lib -DCMAKE_INSTALL_BINDIR=bin \
    -DCMAKE_POLICY_VERSION_MINIMUM=3.5 "$@"
  cmake --build _build -j "$jobs"
  cmake --install _build
}

cd "$work/src/opus"
./configure --host="$host" --prefix="$prefix" --disable-shared --enable-static --disable-doc --disable-extra-programs
make -j "$jobs"
make install

# OpenSSL provides SRT encryption and DTLS for WHIP. TLS (RTMPS, HTTPS) stays on Windows SChannel.
# no-autoload-config keeps OpenSSL from reading a config file under C:\ssl.
cd "$work/src/openssl"
./Configure mingw64 --cross-compile-prefix="$host-" no-shared no-tests no-apps no-docs no-legacy no-module no-autoload-config \
  --prefix="$prefix" --libdir=lib --openssldir=/ssl
make -j "$jobs" build_libs
make install_dev

cd "$work/src/srt"
# ENABLE_CXX_DEPS would add -lgcc_s, which conflicts with a static link.
cm -DENABLE_SHARED=OFF -DENABLE_STATIC=ON -DENABLE_CXX_DEPS=OFF -DUSE_STATIC_LIBSTDCXX=ON \
  -DENABLE_ENCRYPTION=ON -DUSE_ENCLIB=openssl-evp -DENABLE_APPS=OFF -DENABLE_UNITTESTS=OFF
sed -i 's/^Libs.private:.*/& -lstdc++ -lpthread/' "$prefix/lib/pkgconfig/srt.pc"
cat "$prefix/lib/pkgconfig/srt.pc"

cd "$work/src/libvpl"
# MinGW leaves _MSC_VER undefined, which would otherwise enable old MSVC shims.
sed -i 's/^#if _MSC_VER < 1400/#if defined(_MSC_VER) \&\& _MSC_VER < 1400/' libvpl/src/windows/mfx_dispatcher_defs.h
cm -DBUILD_SHARED_LIBS=OFF -DBUILD_TESTS=OFF -DINSTALL_EXAMPLES=OFF
sed -i 's/^Libs.private:.*/& -lstdc++/' "$prefix/lib/pkgconfig/vpl.pc"

cd "$work/src/nv-codec-headers"
make install PREFIX="$prefix"

cp -r "$work/src/amf/AMF" "$prefix/include/AMF"

# 3. FFmpeg. Only the codecs and inputs PulseCast uses are enabled.
cd "$work/src/ffmpeg"
# PulseCast modification, Jan 2, 2027: split the TLS backends. FFmpeg's SChannel DTLS backend
# fails on STUN packets and never negotiates use_srtp, so WHIP cannot connect. Keep SChannel,
# with its Windows trust store and revocation checks, for TLS and use OpenSSL for DTLS only.
# The edits live in this script so the source archive carries them.
edit() { # edit FILE PERL_SUBSTITUTION
  perl -0pi -e "$2 or die qq(Patch did not apply to $1\n)" "$1"
}
edit configure 's/^schannel_conflict="openssl /schannel_conflict="/m'
edit libavformat/tls_schannel.c 's/\b(ff_ssl_gen_key_cert|ff_ssl_read_key_cert|ff_tls_set_external_socket|ff_dtls_export_materials|ff_dtls_protocol)\b/${1}_unused/g'
# The renamed functions lose their tls.h prototypes, and FFmpeg builds with -Werror=missing-prototypes.
edit libavformat/tls_schannel.c 's/^(int ff_\w+_unused\(.*\))$/$1;\n$1/mg'
edit libavformat/tls_openssl.c 's/\bff_tls_protocol\b/ff_tls_protocol_unused/g'
# DTLS peers use self-signed certificates. Never read default CA files under C:\ssl.
edit libavformat/tls_openssl.c 's/\} else \{\n(\s*if \(!SSL_CTX_set_default_verify_paths)/} else if (!s->is_dtls) {\n$1/'
# WHIP must fail unless the peer's DTLS certificate matches the SHA-256 fingerprint in the SDP
# answer. Upstream 9.0.2 stores that fingerprint but never compares it. Based on upstream peer_fp.
GIT_CEILING_DIRECTORIES="$work" git apply --verbose - <<'PATCH'
diff --git a/libavformat/tls.h b/libavformat/tls.h
index f2f4f89..885a1a2 100644
--- a/libavformat/tls.h
+++ b/libavformat/tls.h
@@ -57,6 +57,7 @@ typedef struct TLSShared {
     const AVClass *class;
     char *ca_file;
     int verify;
+    char *peer_fp;
     char *cert_file;
     char *key_file;
     int listen;
@@ -106,6 +107,7 @@ typedef struct TLSShared {
     {"mtu", "Maximum Transmission Unit", offsetof(pstruct, options_field . mtu), AV_OPT_TYPE_INT,  { .i64 = 0 }, 0, INT_MAX, .flags = TLS_OPTFL}, \
     {"cert_pem",   "Certificate PEM string",              offsetof(pstruct, options_field . cert_buf),  AV_OPT_TYPE_STRING, .flags = TLS_OPTFL }, \
     {"key_pem",    "Private key PEM string",              offsetof(pstruct, options_field . key_buf),   AV_OPT_TYPE_STRING, .flags = TLS_OPTFL }, \
+    {"peer_fp", "Peer certificate SHA-256 fingerprint", offsetof(pstruct, options_field . peer_fp), AV_OPT_TYPE_STRING, .flags = TLS_OPTFL }, \
     FF_TLS_CLIENT_OPTIONS(pstruct, options_field)
 
 int ff_tls_parse_host(TLSShared *s, char *hostname, int hostname_size, int *port_ptr, const char *uri);
diff --git a/libavformat/tls_openssl.c b/libavformat/tls_openssl.c
index 48b4a22..6c16a33 100644
--- a/libavformat/tls_openssl.c
+++ b/libavformat/tls_openssl.c
@@ -25,6 +25,8 @@
 #include "network.h"
 #include "os_support.h"
 #include "libavutil/time.h"
+#include "libavutil/avstring.h"
+#include "libavutil/mem.h"
 #include "libavutil/random_seed.h"
 #include "url.h"
 #include "tls.h"
@@ -630,6 +632,35 @@ static void openssl_info_callback(const SSL *ssl, int where, int ret) {
     }
 }
 
+/* Accept any chain here. dtls_handshake() checks the fingerprint afterward. */
+static int accept_any_chain(int preverify_ok, X509_STORE_CTX *ctx)
+{
+    return 1;
+}
+
+static int check_peer_fingerprint(URLContext *h)
+{
+    TLSContext *c = h->priv_data;
+    X509 *cert = SSL_get0_peer_certificate(c->ssl);
+    char *fingerprint = NULL;
+    int ret;
+
+    if (!cert) {
+        av_log(h, AV_LOG_ERROR, "No peer certificate for fingerprint verification\n");
+        return AVERROR(EIO);
+    }
+    ret = x509_fingerprint(cert, &fingerprint);
+    if (ret < 0)
+        return ret;
+    if (av_strcasecmp(c->tls_shared.peer_fp, fingerprint)) {
+        av_log(h, AV_LOG_ERROR, "Peer certificate fingerprint mismatch\n");
+        ret = AVERROR(EIO);
+    } else
+        ret = 0;
+    av_freep(&fingerprint);
+    return ret;
+}
+
 static int dtls_handshake(URLContext *h)
 {
     TLSContext *c = h->priv_data;
@@ -681,8 +712,16 @@ static int dtls_handshake(URLContext *h)
         }
     }
     /* Check whether the handshake is completed. */
-    if (SSL_is_init_finished(c->ssl) != TLS_ST_OK)
+    if (SSL_is_init_finished(c->ssl) != TLS_ST_OK) {
+        ret = AVERROR(EIO);
         goto end;
+    }
+
+    if (c->tls_shared.peer_fp) {
+        ret = check_peer_fingerprint(h);
+        if (ret < 0)
+            goto end;
+    }
 
     ret = 0;
 end:
@@ -814,6 +853,8 @@ static int tls_open(URLContext *h, const char *uri, int flags, AVDictionary **op
 
     if (s->verify)
         SSL_CTX_set_verify(c->ctx, SSL_VERIFY_PEER|SSL_VERIFY_FAIL_IF_NO_PEER_CERT, NULL);
+    else if (s->peer_fp)
+        SSL_CTX_set_verify(c->ctx, SSL_VERIFY_PEER|SSL_VERIFY_FAIL_IF_NO_PEER_CERT, accept_any_chain);
 
     if (s->is_dtls && s->use_srtp) {
         /**
diff --git a/libavformat/whip.c b/libavformat/whip.c
index ae2c116..54e18d8 100644
--- a/libavformat/whip.c
+++ b/libavformat/whip.c
@@ -398,6 +398,11 @@ static av_cold int dtls_initialize(AVFormatContext *s)
     av_dict_set_int(&opts, "listen", is_dtls_active ? 0 : 1, 0);
     // Do not verify CA
     av_dict_set_int(&opts, "verify", 0, 0);
+    if (!whip->remote_fingerprint || !whip->remote_fingerprint[0])
+        return AVERROR(EINVAL);
+    ret = av_dict_set(&opts, "peer_fp", whip->remote_fingerprint, 0);
+    if (ret < 0)
+        goto end;
     ret = ffurl_open_whitelist(&whip->dtls_uc, buf, AVIO_FLAG_READ_WRITE, &s->interrupt_callback,
         &opts, s->protocol_whitelist, s->protocol_blacklist, NULL);
     av_dict_free(&opts);
@@ -928,8 +933,9 @@ static int parse_answer(AVFormatContext *s)
         } else if (av_strstart(line, "a=fingerprint:", &ptr) && !whip->remote_fingerprint) {
             /* SDP a=fingerprint format is "<algo> <hex:hex:...>". Skip
              * the algo token, store the hex string for post-handshake compare. */
+            /* Only SHA-256 is compared. Other algorithms are skipped. */
             const char *space = strchr(ptr, ' ');
-            if (space) {
+            if (space && !av_strncasecmp(ptr, "sha-256 ", 8)) {
                 whip->remote_fingerprint = av_strdup(space + 1);
                 if (!whip->remote_fingerprint) {
                     ret = AVERROR(ENOMEM);
PATCH
grep -q check_peer_fingerprint libavformat/tls_openssl.c
# Drop STUN and other non-DTLS datagrams that arrive during the handshake.
edit libavformat/tls_openssl.c 's/(    int ret = ffurl_read\(s->is_dtls \? s->udp : s->tcp, buf, len\);\n)/$1    while (s->is_dtls && ret >= 0 && !ff_is_dtls_packet((const uint8_t *)buf, ret))\n        ret = ffurl_read(s->udp, buf, len);\n/'
./configure --prefix=/pulsecast --cross-prefix="$host-" --arch=x86_64 --target-os=mingw32 \
  --pkg-config=pkg-config --pkg-config-flags=--static --extra-cflags="-I$prefix/include" \
  --extra-ldflags=-static --extra-version="${build#*-}" \
  --disable-autodetect --disable-debug --disable-doc --disable-ffplay --disable-ffprobe \
  --enable-version3 --enable-w32threads --enable-schannel --enable-openssl --enable-mediafoundation --enable-d3d11va \
  --enable-libopus --enable-libsrt --enable-libvpl --enable-ffnvcodec --enable-nvenc --enable-amf \
  --disable-hwaccels --disable-devices --enable-indev=lavfi \
  --disable-encoders --enable-encoder=h264_mf,h264_nvenc,h264_qsv,h264_amf,aac,libopus,pcm_s16le,wrapped_avframe \
  --disable-decoders --enable-decoder=rawvideo,pcm_s16le,wrapped_avframe,mjpeg,h264,aac \
  --disable-demuxers --enable-demuxer=rawvideo,pcm_s16le,image2
for c in H264_MF_ENCODER H264_NVENC_ENCODER H264_QSV_ENCODER H264_AMF_ENCODER AAC_ENCODER LIBOPUS_ENCODER \
  RAWVIDEO_DECODER PCM_S16LE_DECODER WRAPPED_AVFRAME_DECODER MJPEG_DECODER \
  RAWVIDEO_DEMUXER PCM_S16LE_DEMUXER IMAGE2_DEMUXER LAVFI_INDEV \
  FLV_MUXER MP4_MUXER MPEGTS_MUXER TEE_MUXER WHIP_MUXER NULL_MUXER \
  FILE_PROTOCOL PIPE_PROTOCOL RTMP_PROTOCOL RTMPS_PROTOCOL LIBSRT_PROTOCOL HTTPS_PROTOCOL \
  SCALE_FILTER PAD_FILTER ARESAMPLE_FILTER COLOR_FILTER TESTSRC2_FILTER SINE_FILTER; do
  grep -q "^#define CONFIG_$c 1$" config_components.h || { echo "Missing component $c" >&2; exit 1; }
done
grep -q '^#define CONFIG_GPL 0$' config.h
grep -q '^#define CONFIG_SCHANNEL 1$' config.h
grep -q '^#define CONFIG_OPENSSL 1$' config.h
grep -q '^#define CONFIG_NONFREE 0$' config.h
make -j "$jobs"

# 4. The executable must not need MinGW runtime DLLs.
"$host-objdump" -p ffmpeg.exe | sed -n 's/.*DLL Name: //p' | tee "$work/dlls.txt"
if grep -qiE 'libgcc|libstdc|libwinpthread|libssp' "$work/dlls.txt"; then echo "Unexpected runtime DLL" >&2; exit 1; fi

cp ffmpeg.exe "$work/bin/"
cp "$archive"/notices/* "$work/bin/"
{
  echo "FFmpeg build: $build"
  grep '^#define FFMPEG_CONFIGURATION' config.h
  echo
  echo "Toolchain packages:"
  dpkg-query -W gcc-mingw-w64-x86-64-posix g++-mingw-w64-x86-64-posix mingw-w64-x86-64-dev mingw-w64-common binutils-mingw-w64-x86-64 || true
} > "$archive/BUILDINFO.txt"
cp "$archive/BUILDINFO.txt" "$work/bin/BUILDINFO.txt"
for doc in /usr/share/doc/mingw-w64-common/copyright /usr/share/doc/gcc-mingw-w64-x86-64-posix/copyright /usr/share/doc/g++-mingw-w64-x86-64-posix/copyright; do
  [ -f "$doc" ] || { echo "Missing toolchain notice $doc" >&2; exit 1; }
  printf '==== %s ====\n\n' "$doc"
  cat "$doc"
  printf '\n\n'
done > "$work/bin/toolchain-runtime.txt"
cat > "$archive/README.txt" <<EOF
Source code for the FFmpeg build $build used by PulseCast.
inputs/ holds every pinned source archive. ffmpeg-components.json lists their origins and SHA-256 hashes.
build-ffmpeg.sh modifies configure and libavformat/tls.h, tls_schannel.c, tls_openssl.c, and whip.c in FFmpeg (Jan 2, 2027).
To rebuild on Ubuntu with the toolchain in BUILDINFO.txt plus git, cmake, make, nasm, pkg-config, jq, and zip:
  bash build-ffmpeg.sh OUTPUT_DIR .
EOF

tar -C "$work" -cf "$out/$srcname.tar" "$srcname"
rm -f "$out/ffmpeg-$build-win64.zip"
(cd "$work/bin" && zip -q -X "$out/ffmpeg-$build-win64.zip" -- *)
(cd "$out" && sha256sum "ffmpeg-$build-win64.zip" "$srcname.tar" > SHA256SUMS.txt && cat SHA256SUMS.txt)
