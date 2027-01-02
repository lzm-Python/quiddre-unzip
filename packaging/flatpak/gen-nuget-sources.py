#!/usr/bin/env python3
"""从本机 NuGet 缓存生成 Flatpak 用的 nuget-sources.json。

flatpak-builder 在构建阶段没有网络，NuGet 依赖必须作为 sources 提前取得。
本脚本读取 src/App.Avalonia/obj/project.assets.json 里的全部包，逐个从
~/.nuget/packages 找到对应的 .nupkg，算出 sha256，再按官方 nuget 的 URL
规则写出 sources 条目（url 指向 api.nuget.org 的 flatcontainer，sha256 校验）。

用法：
    export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet
    dotnet restore src/App.Avalonia -r linux-x64
    python3 packaging/flatpak/gen-nuget-sources.py
"""
import hashlib
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
ASSETS = os.path.join(ROOT, "src", "App.Avalonia", "obj", "project.assets.json")
OUT = os.path.join(ROOT, "packaging", "flatpak", "nuget-sources.json")

# 这几个包由 org.freedesktop.Sdk.Extension.dotnet8 自带（/usr/lib/sdk/dotnet8/nuget/packages
# 与 lib/packs），版本必须跟扩展里的 SDK 对齐，不能从 nuget.org 另取，否则版本打架。
FROM_SDK_EXTENSION = (
    "microsoft.netcore.app.runtime.linux-x64",
    "microsoft.aspnetcore.app.runtime.linux-x64",
    "microsoft.netcore.app.host.linux-x64",
    "microsoft.netcore.app.crossgen2.linux-x64",
    "microsoft.net.illink.tasks",
)


def main() -> int:
    if not os.path.exists(ASSETS):
        print(f"找不到 {ASSETS}，先跑 dotnet restore src/App.Avalonia -r linux-x64", file=sys.stderr)
        return 1

    with open(ASSETS, encoding="utf-8") as f:
        assets = json.load(f)

    sources = []
    missing = []
    for key, info in sorted(assets.get("libraries", {}).items()):
        if info.get("type") != "package":
            continue
        name, version = key.split("/")
        low = name.lower()
        if low in FROM_SDK_EXTENSION:
            continue
        nupkg = os.path.join(
            os.path.expanduser("~"), ".nuget", "packages", low, version, f"{low}.{version}.nupkg"
        )
        if not os.path.exists(nupkg):
            missing.append(key)
            continue
        digest = hashlib.sha256()
        with open(nupkg, "rb") as f:
            for chunk in iter(lambda: f.read(1 << 20), b""):
                digest.update(chunk)
        sources.append(
            {
                "type": "file",
                "url": f"https://api.nuget.org/v3-flatcontainer/{low}/{version}/{low}.{version}.nupkg",
                "sha256": digest.hexdigest(),
                "dest": "nuget-sources",
                "dest-filename": f"{low}.{version}.nupkg",
            }
        )

    if missing:
        print("以下包在本地缓存里没有 nupkg，无法生成校验值：", file=sys.stderr)
        for m in missing:
            print("  " + m, file=sys.stderr)
        return 2

    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(sources, f, indent=2, ensure_ascii=False)
        f.write("\n")

    print(f"已写 {OUT}，共 {len(sources)} 个包")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
