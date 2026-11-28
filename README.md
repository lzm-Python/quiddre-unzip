# Quiddre Unzip

一个免安装的 Windows 解压工具。单文件 EXE，双击即用，不写注册表、不弹广告、不联网。

作者：lzm-Python

## 能做什么

**解压**
- 常见压缩包：ZIP、7Z、RAR（含 RAR5）、TAR、GZ、BZ2、XZ、LZMA、LZIP、ZSTD、LZ4
- Unix 归档：CPIO、AR、ARJ、LHA/LZH、ARC
- 光盘与安装包（内置 7za 内核）：ISO、UDF、CAB、MSI、NSIS、CHM、WIM、ESD、SWM、DMG、VHD、VHDX、SquashFS、CramFS、RPM、DEB、XAR、WARC、MTREE
- 可执行与分区镜像：ELF、Mach-O、PE、FAT、NTFS、EXT、HFS+、APFS、MBR、GPT、APM
- ZIP 衍生：APK、JAR、WAR、EAR、IPA、XAPK、APKS、APKM、DOCX、XLSX、PPTX、ODT、ODS、ODP、EPUB、CBZ、CBR、NUPKG、VSIX、WHL、CRX
- 游戏与老格式：MPQ（暴雪）、ZOO

**压缩**
- ZIP（含 ZIP64、UTF-8 文件名）
- TAR / TAR.GZ
- GZ（单文件）

**APK 解析**
- 直接读二进制 `AndroidManifest.xml`（AXML）与 `resources.arsc`
- 显示包名、版本号、应用名称、最低/目标 SDK、权限清单、入口 Activity

**安全**
- 拦截路径穿越（`../` 跳出目标目录）
- 单文件与总量上限，防压缩炸弹
- 拒绝解压到 Windows/System32/Program Files
- 先写临时文件再改名，失败不留半截文件

## 不能做什么

- 生成 RAR（RARLAB 授权禁止，只能解不能压）
- 解 ACE、UHA（格式私有，唯一实现带授权限制）
- 反编译 dex 成 Java 源码
- 打开加密的 DMG / APFS / LUKS 卷
- 虚拟磁盘（VMDK / QCOW2）浏览：1.0 未包含，计划 1.1 加入

## 构建

需要 .NET 8 SDK（任意一台 Windows 机器）。

```powershell
./build.ps1
```

产物在 `dist/Quiddre Unzip.exe`，单文件，自包含运行时，目标机器不用装 .NET。

## 目录结构

```
src/Core       解压引擎、格式识别、APK 解析、MPQ/ZOO 读取
src/App        WinForms 界面
src/Probe      控制台自测
src/tools      构建时生成，放 7za.exe（不入库）
```

## 许可

本项目源码采用 MIT 许可。

内置组件：
- SharpCompress（MIT）
- 7-Zip / 7za.exe（GNU LGPL，含 unRAR 限制条款，仅用于解压 RAR，不用于生成 RAR）
- Quiddre 自研的 AXML/ARSC 解析、MPQ 读取、ZOO 读取、TAR 写入

## 说明

这是个人项目，永久免费，不含广告与推广。
