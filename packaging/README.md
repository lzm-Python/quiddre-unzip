# Linux 分发与 Flathub 上架

Quiddre 解压 1.8.0 起有原生 Linux 版：界面用 Avalonia 重写，格式内核直接复用
`src/Core`（与 Windows 版同一套解析代码），7-Zip 内核按平台自动探测。

## 目录

| 路径 | 作用 |
| --- | --- |
| `packaging/linux/build-linux.sh` | 一键出 `dist/QuiddreUnzip-<版本>-linux-x64.tar.gz` 与 `dist/quiddre-unzip_<版本>_amd64.deb` |
| `packaging/linux/*.desktop` | 应用菜单项（`Exec=quiddre-unzip %f`，双击压缩包可直接打开） |
| `packaging/linux/*.metainfo.xml` | AppStream 元数据，Flathub 与各发行版软件中心读它 |
| `packaging/linux/*.png` | 512×512 图标 |
| `packaging/flatpak/*.yml` | Flathub manifest |
| `packaging/flatpak/gen-nuget-sources.py` | 生成 `nuget-sources.json`（Flatpak 沙箱内没有网络，NuGet 必须提前取源） |

## 打 tar.gz 与 deb

```sh
bash packaging/linux/build-linux.sh
```

- tar.gz 解开即可运行，`./quiddre-unzip` 即启动。
- deb 装完有 `/usr/bin/quiddre-unzip`、菜单项、图标，`dpkg -i` 或 `apt install ./xxx.deb` 都可以。
- 两者都是 self-contained 发布，目标机器不需要预装 .NET；系统侧只需要 X11/字体/ICU/OpenSSL 这些常规库。

## Flathub 上架流程

1. 本机先确认 manifest 能构建：

   ```sh
   flatpak remote-add --if-not-exists --user flathub https://dl.flathub.org/repo/flathub.flatpakrepo
   flatpak install --user flathub org.freedesktop.Platform//25.08 org.freedesktop.Sdk//25.08 \
       org.freedesktop.Sdk.Extension.dotnet8//25.08
   dotnet restore src/App.Avalonia -r linux-x64
   python3 packaging/flatpak/gen-nuget-sources.py
   flatpak-builder --user --install --force-clean build-dir \
       packaging/flatpak/io.github.lzm_python.QuiddreUnzip.yml
   flatpak run io.github.lzm_python.QuiddreUnzip
   ```

   注意：`nuget-sources.json` 由脚本按本机 NuGet 缓存里的 nupkg 算 sha256 生成，
   依赖版本变了就要重新生成；它需要随提交一起交给 Flathub。
   `.NET` 运行时包（`Microsoft.NETCore.App.Runtime.linux-x64` 等）不由本清单提供，
   直接取 `org.freedesktop.Sdk.Extension.dotnet8` 自带的 `/usr/lib/sdk/dotnet8/nuget/packages`，
   这样运行时版本与扩展里的 SDK 严格对齐，脚本里 `FROM_SDK_EXTENSION` 就是这层过滤。

   这套构建命令已在云主机上逐条复现过：用扩展自带的 SDK 8.0.424、
   空 NuGet 缓存、只挂 `nuget-sources` 与扩展离线源，跑出的自包含包能正常启动并解压
   （`--selftest` 通过），并且把 `7zz` 放到 `/app/bin/`、程序目录里不放内核时，
   程序按 Flatpak 的布局找到内核照样解压成功。

2. 打 tag 并建 Release（manifest 里 `commit` 与 `tag` 必须对应）：

   ```sh
   git tag -a v1.8.0 -m "Quiddre Unzip 1.8.0 - first native Linux build"
   git push origin v1.8.0
   ```

   同时把 `dist/` 里的 tar.gz、deb 与 Windows 侧产物传到 Release 资产。

3. 向 Flathub 提 PR（新应用走 `flathub/flathub` 仓库的 new-pr 分支）：

   - fork `flathub/flathub`，基于 `new-pr` 分支建分支；
   - 把 `io.github.lzm_python.QuiddreUnzip.yml`、`nuget-sources.json`、
     `.desktop`、`.metainfo.xml`、图标放进 PR 根目录；
   - 提 PR 到 `flathub/flathub:new-pr`，等 Flathub 的 CI 构建 + 审核。

   审核常见关注点，本 manifest 已按此准备：app-id 用反向域名且与 metainfo 的 `<id>`
   一致；有 `content_rating`；截图用仓库 raw 链接；沙箱权限只开到 home 与可移动介质；
   7-Zip 内核用官方固定版本 + sha256；构建期无网络。

## 已知边界

- 本次没有在本机跑通 `flatpak-builder`：云主机是容器环境，PID namespace 被禁
  （`bwrap --unshare-pid` 与 `unshare -p` 都报 `mount /proc: Operation not permitted`），
  flatpak 的构建沙箱起不来。所以 Flatpak 包本体没有本地产物，真正的构建验证要交给
  一台普通 Linux 桌面（或直接看 Flathub CI）。manifest 里每一段构建命令都已单独复现过，
  但整包构建这一环仍是未验证状态，提 PR 前建议在一台真机上走一遍第 1 步。
- `appstreamcli validate` 已过（本机 0.15.2 只对 `<developer>` 报 info，新版本不报）；
  `desktop-file-validate` 无警告。
- Flatpak 沙箱里首次运行会在 `~/.var/app/io.github.lzm_python.QuiddreUnzip/` 下落配置，
  与 deb/tar.gz 版的 `~/.local/share/Quiddre/` 是两套，互不影响。
- 拖放依赖桌面把路径交给应用，Wayland 与 X11 都支持；未在真机桌面里逐一点测。
