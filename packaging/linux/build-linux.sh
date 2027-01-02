#!/bin/sh
# 打 Linux 分发包：tar.gz（免安装）+ deb（apt 安装）
# 用法：在工程根目录执行  bash packaging/linux/build-linux.sh
# 产物落 dist/：QuiddreUnzip-<版本>-linux-x64.tar.gz / quiddre-unzip_<版本>_amd64.deb
set -e

ROOT=$(cd "$(dirname "$0")/../.." && pwd)
cd "$ROOT"

VER=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/App.Avalonia/Quiddre.Unzip.Ui.csproj | head -1)
[ -n "$VER" ] || { echo "读不到版本号"; exit 1; }
echo "版本 $VER"

export PATH="$HOME/.dotnet:$PATH"
export DOTNET_ROOT="$HOME/.dotnet"

PUB=.work/pub/linux-x64
STAGE=.work/stage
DIST=dist
rm -rf "$PUB" "$STAGE"
mkdir -p "$STAGE" "$DIST"

dotnet publish src/App.Avalonia/Quiddre.Unzip.Ui.csproj \
  -c Release -r linux-x64 --self-contained true -o "$PUB" -v q --nologo

# 内核要有可执行位；publish 时 csproj 的 CopyToOutputDirectory 不带权限
[ -f "$PUB/7zz" ] || { echo "发布目录里没有 7zz"; exit 1; }
chmod +x "$PUB/7zz" "$PUB/QuiddreUnzipUi"

# ---- tar.gz：解压即可跑 ----
PKG="QuiddreUnzip-$VER-linux-x64"
mkdir -p "$STAGE/$PKG"
cp -a "$PUB/." "$STAGE/$PKG/"
cat > "$STAGE/$PKG/quiddre-unzip" <<'EOF'
#!/bin/sh
exec "$(dirname "$0")/QuiddreUnzipUi" "$@"
EOF
chmod +x "$STAGE/$PKG/quiddre-unzip"
cp packaging/linux/io.github.lzm_python.QuiddreUnzip.desktop "$STAGE/$PKG/" 2>/dev/null || true
cp assets/icon-512.png "$STAGE/$PKG/QuiddreUnzip.png" 2>/dev/null || true
cat > "$STAGE/$PKG/安装说明.txt" <<EOF
Quiddre 解压 $VER（Linux x64，免安装）

1. 解压后直接双击 QuiddreUnzipUi，或在终端执行 ./quiddre-unzip
2. 想进应用菜单：把 io.github.lzm_python.QuiddreUnzip.desktop 复制到
   ~/.local/share/applications/，图标 QuiddreUnzip.png 复制到
   ~/.local/share/icons/hicolor/512x512/apps/
3. 自带 7-Zip 内核（同目录 7zz），不需要另外装 p7zip
4. 系统依赖：libx11-6 libice6 libsm6 libfontconfig1 libfreetype6 libicu libssl3
EOF
tar -C "$STAGE" -czf "$DIST/$PKG.tar.gz" "$PKG"

# ---- deb ----
DEB=quiddre-unzip_${VER}_amd64
mkdir -p "$STAGE/$DEB/DEBIAN" \
         "$STAGE/$DEB/usr/lib/quiddre-unzip" \
         "$STAGE/$DEB/usr/bin" \
         "$STAGE/$DEB/usr/share/applications" \
         "$STAGE/$DEB/usr/share/icons/hicolor/512x512/apps" \
         "$STAGE/$DEB/usr/share/doc/quiddre-unzip"
cp -a "$PUB/." "$STAGE/$DEB/usr/lib/quiddre-unzip/"
cat > "$STAGE/$DEB/usr/bin/quiddre-unzip" <<'EOF'
#!/bin/sh
exec /usr/lib/quiddre-unzip/QuiddreUnzipUi "$@"
EOF
chmod +x "$STAGE/$DEB/usr/bin/quiddre-unzip"
install -m644 packaging/linux/io.github.lzm_python.QuiddreUnzip.desktop \
  "$STAGE/$DEB/usr/share/applications/"
install -m644 packaging/linux/io.github.lzm_python.QuiddreUnzip.png \
  "$STAGE/$DEB/usr/share/icons/hicolor/512x512/apps/"
install -m644 packaging/linux/io.github.lzm_python.QuiddreUnzip.metainfo.xml \
  "$STAGE/$DEB/usr/share/doc/quiddre-unzip/" 2>/dev/null || true
cat > "$STAGE/$DEB/DEBIAN/control" <<EOF
Package: quiddre-unzip
Version: $VER
Section: utils
Priority: optional
Architecture: amd64
Maintainer: lzm-Python <lzm-python@users.noreply.github.com>
Homepage: https://lzm-python.github.io/quiddre-unzip/
Installed-Size: $(du -sk "$STAGE/$DEB/usr" | cut -f1)
Depends: libx11-6, libice6, libsm6, libfontconfig1, libfreetype6, libicu66 | libicu70 | libicu71 | libicu72, libssl3
Description: Quiddre Unzip - browse and extract archives
 查看、搜索并解压压缩包：ZIP/7Z/RAR/TAR/GZ/XZ/BZ2/CAB/CPIO/RPM/DEB/XAR/ZSTD
 与 JAR，另可浏览 Unity 资源包、Unreal PAK、Android APK/OBB。
 自带 7-Zip 内核，浅色/深色双主题。
EOF
dpkg-deb --root-owner-group -Zxz -b "$STAGE/$DEB" "$DIST/$DEB.deb" >/dev/null

echo "--- 产物 ---"
ls -lh "$DIST"
