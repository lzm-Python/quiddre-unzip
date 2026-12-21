# Quiddre Unzip

## 1.6.6 变更

**UE `.pak` 现在真能开了（v1~v11）**

之前 1.6.3~1.6.5 里的 `.pak` 读取器只认得自己写的样本。这次拿 Epic 官方 UnrealPak 4.25.3 造了两个真实包当基准，把差距一处一处改掉了：

- 文件尾不再按"倒数 44 字节找魔数"来读：v7 起魔数前有 16 字节密钥 GUID，v4 起有 1 字节"索引是否加密"，v8 起魔数后面还要跟 4×32 字节的压缩方法名表，末尾还可能补零。现在是先认魔数、再按版本回推包头起点。
- v10/v11 的主索引里没有文件名：条目是紧凑位域（偏移/未压缩大小/压缩大小各带一个"32 位够用"标志，6 位方法号，1 位加密，16 位块数，6 位块大小），名字在另一块 Full Directory Index 里，位置靠目录索引的"编码偏移"或"列表下标"反查。这套按引擎源码（`FPakEntryLocation`、`DecodePakEntry`）实现了。
- 条目头的字段顺序也是实测纠正的：偏移、大小、未压缩大小、方法号、20 字节哈希；压缩的紧跟块表（块数 + 每块 16 字节起止），最后才是标志和块大小。不压缩的条目是 53 字节头。
- 压缩块按块独立解（zlib / gzip）。Oodle 会明确说"商业库解不了"，索引加密的包会明确报出来，不再笼统说一句不支持。

**实测过的真实文件**

- `real-ue425-v11.pak`（302,620 B，3 文件全原样存储）：3/3 解开，MD5 与原文件一致。
- `cmp-v11.pak`（2,859 B，2 文件 zlib 压缩、1 文件原样存储）：3/3 解开，MD5 一致；覆盖 108,003 B 双块与 400,000 B 七块的多块路径。
- 自造 v8 样本仍正常，回归没破。

**`.sit / .sitx`：只做识别**

StuffIt 的解码器有版权限制（XADMaster 是 LGPL、约一千六百行 ObjC，塞进闭源主程序不合适）。这个版本的行为是：认得出是 StuffIt，打开时给一句明确的话告诉你该另装什么，而不是判成"未知格式"或吐一堆乱码。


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
- QUP（自建格式，见下）
- TAR、TAR.GZ
- GZ（单文件）

**QUP 格式**

`QUP1` 是本项目自己定的压缩包格式，后缀 `.qup`。想法很简单：容器自己设计，压缩算法用公共的。

- 容器：魔数 `QUP1` + 块表 + 文件表。文件数据按 4 MB 切块，块表里写明每块的原始大小、压缩后大小、压缩方式、CRC32；文件表记录名字、所在块、块内偏移、大小、CRC32。文件表位置可由块表算出，不用额外指针，能随机访问
- 压缩：DEFLATE（`method=1`）。压完不比原样小就退化成原样存（`method=0`），不会越压越大
- 为什么不全自研算法：DEFLATE 是 RFC 1951 标准，任何平台都自带 zlib，别的系统拿这个包不用移植解码器。以后想换算法，加一个 `method` 号就行
- 一套格式两个实现：`docs/qup.js`（网页版，自己写的 LZ77 + 动态 Huffman 编码器）与 `src/Core/Formats/QuP/QuPFormat.cs`（桌面版，走 .NET 的 DeflateStream）。两边互相读对方的包，测过
- 什么都能压：不限扩展名，图片、视频、EXE、别的压缩包都能进包；压不动的自动退化成原样存，不会越压越大；空目录也留得住
- 文件夹直接压：把文件夹拖进主窗口会直接弹出新建压缩包并预填，不需要先在窗口里找"添加文件夹"；ZIP 里同样写目录条目，别的解压软件也认
- 压缩级别对 QUP 也生效：选"仅存储"就完全不压，选"极限"用最大努力

压缩率参考（同一份数据，与 zlib -9 对比）：

| 数据类型 | 原始 | QUP | zlib -9 |
| --- | --- | --- | --- |
| 源码文本 3.8 MB | 3,847,780 | 393,857 | 440,919 |
| 中文重复文本 180 KB | 180,000 | 586 | 587 |
| 随机数据 300 KB | 300,000 | 300,236（存原样） | 300,095 |
| PNG 图片 38 KB | 38,059 | 37,458 | 37,584 |

压多大都行：读写都是流式的，内存里同时只有一块 4 MB 的数据，压 1.2 GB 的包峰值内存 64 MB，解压 1.2 GB 也不超过 200 MB。单包上限 4 TB，实际卡在磁盘剩余空间。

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

## 网页版

不用装东西，浏览器打开就能拖 ZIP 进去看内容，地址：

https://lzm-python.github.io/quiddre-unzip/

托管在 GitHub Pages，纯静态。压缩包不会上传，全部在浏览器内存里解析：读中央目录只取需要的片段，解压时才按需读数据区，所以几百 MB 的包也不会一上来就吃满内存。

- 拖进 ZIP / APK / JAR / DOCX / XLSX / PPTX / EPUB / QUP，左侧出树，右侧预览
- 文本直接看，UTF-8 与 GBK 自动识别；图片、PDF、音频、视频就地打开；其余给十六进制
- 单个文件可保存，也可以一次性打包成新 ZIP 下载
- 零依赖：`docs/zip.js` 里自己实现的 INFLATE，`docs/qup.js` 里自己实现的 DEFLATE 编码器，没有引 fflate、JSZip 之类

网页版只处理 ZIP 结构与 QUP，加密包、RAR、7Z 不做——那部分留给桌面版。

## 界面

界面不引用任何位图资源：工具栏图标（打开、解压全部、解压选中、新建、APK、关于）全部由 `src/App/VectorIcons.cs` 用 GDI+ 矢量路径在运行时绘制，任意缩放不糊。唯一保留的图片是应用图标 `app.ico`。

## 体积

发布时剔除运行时里用不到的 WPF 与设计器程序集（本程序只用 WinForms），单文件从 68.6 MB 降到 51.2 MB：

| 项 | 大小 |
| --- | --- |
| 发布前（含 WPF） | 68,653,818 B |
| 发布后（剔除 WPF） | 51,188,290 B |

剔除清单：`PresentationFramework`、`PresentationCore`、`WindowsBase`、`System.Xaml`、`System.Windows.Forms.Design`、`System.Design`、`System.Drawing.Design`、`UIAutomation*`、`wpfgfx_cor3`、`PenImc_cor3`、`D3DCompiler_47_cor3`、`vcruntime140_cor3`、`Microsoft.DiaSymReader.Native.amd64`。用 MSBuild 目标 `PruneUnusedRuntime` 在打包前从 `ResolvedFileToPublish` 移除，不启用 PublishTrimmed（WinForms 剪裁后启动即崩）。

## 构建

需要 .NET 8 SDK 和网络（首次构建会下载 7-Zip 官方安装包并解包取出内核）。

```powershell
./build.ps1
```

产物：`dist/Quiddre Unzip.exe`，单文件、自包含运行时，目标机器不用装 .NET。

## 发版

推送提交时在说明里带 `[release]`，GitHub Actions 会自动构建并把 EXE 传成 Release 资产，不需要本地打包也不需要 token：

```
git commit -m "feat: 某个改动 [release]"
git push
```

流程在 `.github/workflows/release.yml`：装 .NET 8 → 拉源图生成 ico → 跑 `build.ps1`（自动下载 7-Zip 内核）→ 按 csproj 里的 `<Version>` 打 tag 并上传 `Quiddre-Unzip-<版本>.exe`。也可以到仓库 Actions 页面手动触发。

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

## 1.6.5 变更

- 新增 `.lzo` / `.lzop`（lzop）。7-Zip 不认这个格式，所以容器解析和 LZO1X 解压都是自己写的：头部按 lzop 1.04 规范读（9 字节魔数、大端整数、成员名、可选 extra 字段），数据块照 lzop 的块格式来（未压缩长度、压缩长度、可选 adler32/crc32、方法 1/2/3），多文件归档就是把多个成员首尾接起来。界面里认出方法号，会显示成 LZO1X-1 / LZO1X-1(15) / LZO1X-999。
- 校验用的是官方实现产出的文件：云主机上从源码编了 liblzo2 2.10 和 lzop 1.04，用它压出 6 个真实 `.lzop`（-1、-1(15)、-999、不可压块、不带校验、三文件归档），本机全部解出，MD5 跟源文件逐个对上。样本存在仓库 `testdata/lzop/`。
- 解压时逐块核对 adler32 / crc32（文件里有就核），坏块会指名报错，不会悄悄吐出坏数据。大文件按块解到临时文件，不整包读进内存。

UE `.pak` 这一轮的进展（没做完，照实写）：用 Epic 官方 UnrealPak 4.25.3 现造了一个真实 pak（302,620 字节、3 个文件、v11），拿它一试发现两处跟老版本不一样：

1. pak 信息不紧贴文件尾，后面还有 143 字节补零，所以按"尾巴倒数 44 字节找魔数"会直接找不到。
2. v11 的主索引里不带文件名，只有偏移和大小；文件名单独放在 Full Directory Index 里。现在这套只读主索引的代码读不出名字。

所以 `.pak` 的真实文件验证这次只走到"看清差异"，v10/v11 的二级索引（Path Hash Index / Full Directory Index）还没实现。真实样本已存进仓库 `testdata/pak/`。

`.sit` / `.sitx` 仍是空的：StuffIt 5 是闭源格式，没有公开可用的参考实现，真要做只能引第三方 LGPL 解码器（XADMaster 那套，约 1600 行 Objective-C）。这一步涉及授权选择，等定。
## 1.6.4 变更

拿真实文件回炉，把上一条"用自建样本验的"三处补掉了一大半：

- Unity 资源包按真实文件重写了读法。之前自建样本按小端写，真实包一读就崩：头部 4 个整数、块表、目录表全是大端；节点名后面不补齐（补了就整体错一位，名字会被吃掉首字母）；新版 Unity 还把块表按 16 字节对齐、数据区再对齐一次，所以改成"从表头往后扫一小段，谁能解出合法表就用谁"，数据区起点也一样自动试。
- `.unityweb` 剥完外壳如果是 `UnityWebData1.0` 容器，就按里面的文件表列条目，不再整包当一个文件。真实 `.data.unityweb` 里装的是 `data.unity3d`、`Il2CppData/Metadata/global-metadata.dat`、`boot.config` 这些。
- `.Z` 用官方 Ncompress 5.1 生成的样本验过了：7-Zip 解出 5,520 B，MD5 与源文件一致。顺手修了单流格式列表为空的问题（`.Z` 以前能解但界面显示 0 个条目），现在补一条占位条目。

实测（这次全是真实文件，不是自建样本）：

- 真实 Unity 2019.4.4f1 资源包 1,042,611 B：列出 `globalgamemanagers` / `Resources/unity_builtin_extra` / `sharedassets0.assets` / `level0` / `resources.assets` 等 6 条，6/6 解出。
- 真实 Unity 6000.3.10f1（Unity 6）资源包 169,044 B：5 条，5/5 解出。
- 真实 `.data.unityweb` 两个（1,246,716 B / 1,568,100 B，brotli 外壳）：分别列出 6 条和 5 条，全解。
- 官方 compress 生成的 `.Z`：识别为 COMPRESS，解出 5,520 B。

仍然缺的：`.lzo`、`.sit/.sitx` 还是没做（本机装不上 lzop，也没有可靠的参考实现）；UE 的 `.pak` 只有自建样本，网上没找到能直接下载的真实 pak。
## 1.6.3 变更

- 新增 Unity WebGL 的 `.unityweb`：外壳是 gzip 就按 gzip 剥，不是就按 brotli 剥（这个格式没有自己的魔数，只能按扩展名先接住，免得跟普通 `.gz` 撞车）。
- 剥完先看是不是 `UnityFS`——是的话直接按资源包列目录、按条目解；不是（`.data` / `.wasm` / `.js` 这些）就当单文件交出来，名字取掉 `.unityweb` 后缀。
- 中间结果落临时文件，关掉即删，不留在硬盘上。
- 实测三条：gzip 外壳的 bundle（2 条 Assets）→ 解出 2/2；brotli 外壳的同一份 bundle → 解出 2/2；gzip 装纯文本 → 单条 `纯文本`，3,100 B。
## 1.6.2 变更

- 新增 Unity 的 AssetBundle（`UnityFS`）：认 8 字节头魔数，不靠扩展名，`.bundle`、`.assetbundle` 这些通用后缀的普通文件不会被误认成资源包。
- 块表按规范解（不压缩 / LZ4 / LZ4HC / LZMA），块表在文件头（`0x80` 位为 0）和文件尾（`0x80` 为 1）两种情况都支持；目录里对齐按“当前位置补到 4 字节”处理，和主流工具一致。
- 数据块打开时按序解到临时文件（`FileOptions.DeleteOnClose`），取文件就是按偏移切片，内存只跟缓冲区有关；大包不会整包读进内存。
- LZ4 自己实现（裸块，含回指拷贝）；LZMA 块 .NET 没有现成解码器，补 13 字节 .lzma 头后交给随包 7-Zip 解。
- 实测：自建两个 `UnityFS`（一个全不压缩、一个走 LZ4），各 2 条（320 B 文本 / 50 KB 二进制），解出 2/2，文本与 SHA256 全对；LZ4 回指路径另用 `abcd`+回指 4 的手写块单测，解出 `abcdabcdXY` 正确。
## 1.6.1 变更

- 新增虚幻引擎 `.pak`（自研解析）：魔数 `5A 6F 12 E1` 在文件尾，先探尾巴再决定是不是 UE 包——Chrome 的 resources.pak、Quake 的 pak 不会被误认。
- 索引里的条目排法各版本不同（有没有时间戳、有没有加密标志、有没有压缩块表），不靠版本号猜，而是把三种开关组合都试一遍，**只有正好把索引读完、且所有偏移都落在数据区的排法才采用**，最后一段字节差一个都不认。
- 加密索引（v7+ 的 GUID + 标志）和带加密的条目直接报“要游戏自己的密钥”。
- 条目内容支持不压缩与 Zlib（方法号 0 / 1），Gzip（2）也接上了。挂载点里 `../../../项目名/Content/` 这类前缀保留成目录，`../` 开头会被削掉。
- 实测：自建 v1 / v4 / v8 三种包（v1 带时间戳、v8 带压缩块表），各 3 条（5 KB 明文 / 8 KB 文本走 Zlib / 100 KB 二进制），条目名与大小全对，解出 3/3，明文 SHA256 与 Zlib 解压内容都与原数据一致。
- 说明：手上没有真实游戏 pak，验证用的是按格式规范自己写的样本包；真游戏包如果碰上定制版本会明确报“索引读不通”，不会乱解。
## 1.6.0 变更

- 新增 Godot 引擎的 `.pck` 资源包（自研解析，不走 7-Zip）：认 `GDPC` 魔数，v1（Godot 3）与 v2（Godot 4）两套表结构都支持，`rel_filebase` 标志、路径 4 字节补齐、每条 MD5/flags 都按规范读；加密包（flags bit0）直接报“要用作者给的密钥”，不乱解。
- 包里带 `res://` 前缀的路径落地时会去掉，解出来就是 `icon.png`、`scenes/main.tscn` 这种能直接用。
- 实测：自建 v2（4.2.1）与 v1（Godot 3）两个样例包，各 3 个条目（3 KB 图 / 34 B 文本 / 100 KB 二进制），条目名与大小全对，解出 3/3 且 SHA256 与原始数据一致。
## 1.5.3 变更

- 分卷包合并读取：点到 `.002` `.r01` `.z03` `.part2.rar` `.part10.rar` 任意一卷，自动回卷首（`.001` / 同名 `.rar` / 同名 `.zip` / `.part1.rar`），合并交给 7-Zip。`part10 → part1`、`part02 → part01` 两种命名都认。
- 界面显示 `ZIP 分卷压缩包 / 7Z 分卷压缩包 / RAR 分卷压缩包`，省得看到一堆 `.001` 不知道是什么。
- 实测：2 MB 随机数据切成 21 卷（`arc.zip.001…021`、`arc7.7z.001…021`），点第 5 卷 `arc.zip.005` 与第 13 卷 `arc7.7z.013` 都能直接打开、解出 `random.bin`，SHA256 与原文件一致。
- 缺口：RAR 分卷（`.r00`）与 zip 分卷（`.z01`）没有真实样本——7-Zip 能建 zip/7z 分卷，建不了 rar（授权问题），所以这两种只验了文件名映射，没做端到端。
## 1.5.2 变更

- 新增自解压包（SFX）识别：拖进来的 `.exe` 先按 PE 外壳放过，再全文件扫 7z（`37 7A BC AF 27 1C`）、RAR（`52 61 72 21 1A 07`）、ZIP（`50 4B 03 04`）三种尾巴签名，命中就当压缩包打开，扫描按 1 MB 分块、块间留 5 字节尾巴防止签名被切断。
- 只认压缩软件做的 SFX；Inno / NSIS 这类纯安装器扫不到压缩流，还是按普通 exe 处理，不乱开。
- 打开对话框的过滤器加了 `*.exe`，不用再切“所有文件”。实测：给 notepad.exe 尾巴接一个 2 文件的 zip，标题栏认成“自解压样例.exe”，正文 `压缩包 · 14 B · 2 个文件`，a.txt / b.txt 都能列出来；7-Zip 自己也认同一个文件（Type = zip, 2 files）。
## 1.5.1 变更

- 新增 `.br`（Brotli）：用 .NET 自带 Brotli 流解，打开时流式解到临时文件拿长度，之后按条目读、按条目取，内存只跟缓冲区有关。1.91 MB 的样本（一半文本一半随机）解回来逐字节一致。
- 新增 `.Z / .taz`（Unix compress）：交给随包 7-Zip 内核解，格式识别按魔数 `1F 9D`。说明一下：本机翻遍了没找到真正的 LZW `.Z` 样本（找到的那个 `NOTICES.Z` 其实是改名的 gzip），所以这条路只验到“识别正确 + 7-Zip 支持该格式”，端到端还没跑过；等有真实样本补测，补上以后不升版本号，直接写进这里的记录。
- `.lzo / .lzop` 和 `.sit / .sitx` 这次没做：7-Zip 不支持这两种，我手上也没有可靠参考实现和样本，硬写出来只会是“看起来能打开、实际解错”，先不做。
## 1.5.0 变更

- 补齐 ZIP 家族：`.aab`（安卓 App Bundle）、`.obb`（安卓数据包）、`.ipsw`（iOS 固件）、`.msix / .appx / .msixbundle / .appxbundle`（Windows 商店包）、`.xpi`（火狐扩展）、`.mcpack / .mcworld / .mcaddon`（Minecraft 基岩版资源包/世界/整合包）、`.apkg`（Anki 卡片包）、`.pages / .numbers / .key`（iWork 文档包）。
- 这类文件本质都是 zip，以前要么被当成普通 ZIP 打开、要么干脆不认；现在按扩展名给出正确类型名（头部显示“Minecraft 基岩包”“AAB 安卓应用包”等），列表图标也统一到三层蓝紫那枚。
- `FormatDb.Resolve` 改了一处判断顺序：zip 魔数只能证明“这是个 zip”，具体是 aab 还是 msix 由扩展名说了算，避免所有 ZIP 家族都被写成“ZIP 压缩包”。
- 关联图标的范围跟着扩到 `.aab .obb .ipsw .msix .appx .xpi .mcpack .mcworld .mcaddon .apkg`。
## 1.4.2 变更

- 新增 `QUP-SPEC.md`：QUP1 的完整二进制规范，文件头、块描述表、文件表、CRC、压缩方式编号、读写端要求、最小读取伪代码都写清了，别的语言照着实现就能读 QUP。
- 新增命令行工具 `qup.exe`（NativeAOT，单文件约 1.4 MB，不依赖 .NET 运行时）：
  - `qup c 包.qup 文件或目录...` 新建包，目录连子树一起收
  - `qup l 包.qup` 列内容
  - `qup x 包.qup [目标目录]` 解包，默认解到包名同名文件夹
  - `qup t 包.qup` 校验每个块和每个文件，坏块会指出是第几块
  - `qup i 包.qup` 看块数、原始体积、压缩比、条目压缩方式分布
- 写入端去掉文件表每条多算的 2 字节零填充：碎文件多的包每个文件省 2 字节，读取端对老包照旧兼容（尾部多余字节忽略）。
- 界面版仍是 1.4.1 那套图标和功能，只跟这一版对齐了打包。
## 1.4.1 变更

- 压缩包统一图标：三层堆叠加一条靠右的竖拉链，配色沿用应用图标的蓝紫渐变（#3083FF → #6D3AE5），渐变填充配细描边。zip/zipx/rar/7z/qup/tar/tgz/gz/xz/bz2/zst/iso/cab/wim/dmg/chm/rpm/deb 全部用这一枚，界面列表和资源管理器里一样。
- 列表图标由 16px 放大到 22px，字母可辨；列宽修正，横向滚动条消失。
- 图标仍全部为 GDI+ 矢量现绘，不引入任何图片资源（应用图标除外）；导出成多尺寸 ICO（16/20/24/32/48/64/128/256）供资源管理器调用。
- 工具栏新增“关联图标”按钮：一键把本机 zip / rar / 7z / qup 等压缩包的显示图标换成新样式，只改图标，不动打开方式。
## 1.4.0 变更

- 界面重做：白底扁平工具栏、虚线拖放空状态、文件类型彩色矢量图标（全部 GDI+ 现绘，除应用图标外不含位图）、顶部摘要条、带速度与剩余时间的状态栏。
- 解压容错：单个条目失败不再中断整包（非法文件名、同名冲突、被占用、无权限都只跳过该条），冲突自动改名，失败清单落到 `解压失败清单.txt`。
- 深压支持：7Z / XZ / LZMA 改由随包 7-Zip 内核解压，突破 SharpCompress 的 LZMA2 字典 64 MB 限制。
- 新建压缩包窗口重做：添加文件/文件夹、移除、清空、体积统计、自动输出路径、进度条。
- 发布体积 48.8 MB（原 51.2 MB）。

## 说明

个人项目，永久免费，不含广告与推广。

