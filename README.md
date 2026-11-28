# Quiddre Unzip

免安装的 Windows 解压工具。单文件 EXE，双击即用，不写注册表、不弹广告、不联网。

作者：lzm-Python

## 能做什么

**解压（50 种以上）**

- 常见压缩：ZIP、7Z、RAR（含 RAR5）、TAR、GZ、BZ2、XZ、LZMA、LZIP、ZSTD、LZ4
- Unix 归档：CPIO、AR、ARJ、LHA/LZH、ARC
- 光盘与安装包：ISO、UDF、CAB、MSI、NSIS、CHM、WIM、ESD、SWM、DMG、XAR、RPM、DEB、WARC、MTREE
- 镜像与虚拟机：VHD、VHDX、VMDK、QCOW2、VDI
- 文件系统镜像：FAT、NTFS、EXT2/3/4、HFS+、APFS、SquashFS、CramFS、MBR、GPT、APM
- 可执行文件：ELF、Mach-O、PE
- ZIP 衍生：APK、JAR、WAR、EAR、IPA、XAPK、APKS、APKM、DOCX、XLSX、PPTX、ODT、ODS、ODP、EPUB、CBZ、CBR、NUPKG、VSIX、WHL、CRX
- 游戏与老格式：MPQ（暴雪）、ZOO

**压缩**

- ZIP（ZIP64、UTF-8 文件名）
- TAR、TAR.GZ
- GZ（单文件）

**APK 解析**

- 直接读二进制 `AndroidManifest.xml`（AXML）与 `resources.arsc`，不依赖第三方工具
- 显示包名、版本、应用名称、最低/目标 SDK、权限清单、入口 Activity

**安全**

- 拦截路径穿越（`../` 跳出目标目录）
- 单文件与总量上限，防压缩炸弹
- 拒绝解压到 Windows / System32 / Program Files
- 先写临时文件再改名，失败不留半截文件

## 不能做什么

- 生成 RAR。RARLAB 只授权解压，压缩必须用 WinRAR 本体
- 解 ACE、UHA。这两个格式没有公开的完整实现
- 反编译 dex 成 Java 源码。这是反编译器的活，不是解压
- 打开加密的 DMG / APFS / LUKS 卷
- 安装 APK、运行包内程序（只解析信息、只解文件）

## 实现方式

| 层 | 用什么 | 负责什么 |
| --- | --- | --- |
| 托管内核 | SharpCompress（MIT） | ZIP、RAR、7Z、TAR、GZ、BZ2、XZ 等纯托管格式 |
| 原生内核 | 7-Zip 25.01 的 `7z.exe` + `7z.dll`（LGPL） | ISO、CAB、MSI、WIM、DMG、VMDK、QCOW2、NTFS、APFS 等 |
| 自研 | 本仓库 `src/Core/Formats` | AXML/ARSC 解析、MPQ 读取、ZOO 读取、TAR 写入 |

格式识别先看文件头（魔数），魔数不认识再退回扩展名，所以改后缀的文件也能正常打开。

## 构建

需要 .NET 8 SDK 和网络（首次构建会下载 7-Zip 官方安装包并解包取出内核）。

```powershell
./build.ps1
```

产物：`dist/Quiddre Unzip.exe`，单文件、自包含运行时，目标机器不用装 .NET。

## 目录结构

```
src/Core          解压引擎、格式识别、APK 解析、MPQ/ZOO 读取
src/App           WinForms 界面
src/Probe         控制台自测
tools/            构建时生成，放 7z.exe / 7z.dll（不入库）
```

## 许可

本项目源码采用 MIT 许可。

内置组件：
- SharpCompress（MIT）
- 7-Zip 25.01（GNU LGPL，含 unRAR 限制条款，仅用于解压 RAR，不用于生成 RAR）
- 自研的 AXML/ARSC 解析、MPQ 读取、ZOO 读取、TAR 写入

## 说明

个人项目，永久免费，不含广告与推广。
