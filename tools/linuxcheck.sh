#!/usr/bin/env bash
# Linux 侧自检：把 7zz 归位，跑全格式回归 + 7-Zip 内核专项。
# 用法：bash tools/linuxcheck.sh [7z 二进制路径]
set -e
root="$(cd "$(dirname "$0")/.." && pwd)"
engine="${1:-$root/tools/7zz}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"
cd "$root"

if [ ! -x "$engine" ]; then
  echo "没找到 7-Zip 内核：$engine" >&2
  echo "从 https://github.com/ip7z/7zip/releases 取 7z2607-linux-x64.tar.xz，解出来的 7zz 放到 tools/ 下；" >&2
  echo "或者把已有 7zz 的路径当第一个参数传进来。" >&2
  exit 1
fi

echo "== 编译 =="
dotnet build src/Regress -c Release -v q --nologo
dotnet build tools/enginecheck -c Release -v q --nologo

reg="$root/src/Regress/bin/Release/net8.0"
chk="$root/tools/enginecheck/bin/Release/net8.0"
mkdir -p "$reg/tools" "$chk/tools"
cp -f "$engine" "$reg/tools/7zz"
cp -f "$engine" "$chk/tools/7zz"
chmod +x "$reg/tools/7zz" "$chk/tools/7zz"

echo
echo "== 全格式回归 =="
"$reg/Quiddre.Regress" testdata --out testdata/regress-result.json --baseline testdata/baseline.json

echo
echo "== 7-Zip 内核专项 =="
"$chk/EngineCheck"
