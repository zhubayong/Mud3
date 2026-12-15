# Mud3-Android

Android 客户端（`com.strata.mud3`）的独立源码仓库。本仓库由 `D:\Mud3_Source\ZDApp` 与 Strata-Qwen 的 Zircon 源码按 Android 编译闭包复制建立，复制内容逐字节保真，之后只做了使仓库自洽所必需的最小修改。

## 1. 来源追溯

- 复制日期（T0）：`2026-12-15T13:44:45.3849850+08:00`
- 源目录没有 Git 仓库，因此**无源 commit** 可引用；本仓库提交①是源码快照。为安全起见，入库前已排除含明文测试账号的 `autologin.txt.sample`，并清除了 `AndroidHost.cs` 中测试钩子的默认明文密码。
- 提交①（源码快照）：`f389834` — `import: verbatim copy of Android client sources (ZDApp + SQ Zircon Client/LibraryCore/RenderingCore)`
- 复制文件数：322 个（29,470,125 字节），详见 `tools\ImportMap.ps1`。
- C1~C8 源绝对路径：
  - C1（ZDAPP 根目录白名单，11 个文件）：`D:\Mud3_Source\ZDApp`
  - C2：`D:\Mud3_Source\ZDApp\Properties`
  - C3：`D:\Mud3_Source\ZDApp\Assets`
  - C4：`D:\Mud3_Source\ZDApp\paycode_real`
  - C5：`D:\Mud3_Source\ZDApp\paycode_src`
  - C6：`D:\Mud3_Source\Strata-Qwen-buddy\Mud3-2027-交付-0-2期-DSH-261111\Zircon_source - add_python\Zircon\Client`
  - C7：`D:\Mud3_Source\Strata-Qwen-buddy\Mud3-2027-交付-0-2期-DSH-261111\Zircon_source - add_python\Zircon\LibraryCore`
  - C8：`D:\Mud3_Source\Strata-Qwen-buddy\Mud3-2027-交付-0-2期-DSH-261111\Zircon_source - add_python\Zircon\RenderingCore`

## 2. 目录结构

```
Mud3-Android\
├─ ZirconDroidApp\   Android 宿主工程（入口、Assets、Manifest、工程文件）
├─ Client\           Android 客户端业务代码（Zircon Client）
├─ LibraryCore\      公共库
├─ RenderingCore\    渲染库
├─ tools\            复制 / 校验脚本（ImportMap.ps1、Import-FromSource.ps1、Verify-Import.ps1）
├─ .gitignore
├─ .gitattributes
├─ Mud3-Android.sln
└─ README.md
```

## 3. 编译命令

在 Windows PowerShell 5.1 中执行以下命令构建 Release 签名 APK：

```powershell
$env:JAVA_HOME='C:\Program Files (x86)\Android\openjdk\jdk-17.0.14'; $env:ANDROID_HOME='C:\Program Files (x86)\Android\android-sdk'; dotnet build "D:\Mud3_Source\Mud3-Android\ZirconDroidApp\ZirconDroidApp.csproj" -c Release -r android-arm64 -p:AndroidPackageFormat=apk
```

产物：`ZirconDroidApp\bin\Release\net10.0-android\android-arm64\com.strata.mud3-Signed.apk`。

> 打包形态说明：上述命令会启用 .NET Android AOT，产物包含 `lib/*/libaot-*.so` 且带 v1 JAR 签名（`META-INF/*.SF` / `*.RSA`）。源工程 `ZirconDroidApp\rebuild.sh` 的旧构建命令带有 `-p:RunAOTCompilation=false -p:PublishTrimmed=false -p:EnableLLVM=false -p:AndroidEnableFastDeployment=false` 等参数；现网参照 APK 也不含 `libaot-*.so`。两者 Assets 一致（16 个文件 / 22,555,729 字节）。本仓库默认编译命令保持上述命令不变，是否改用参照包的构建参数由维护者决定。

## 4. 签名

- Release 签名默认使用仓库之外的证书 `D:\Mud3_Source\Keys\mud3-release.jks` 与密码文件 `D:\Mud3_Source\Keys\pass.txt`；密码通过 `file:` 前缀读取，不明文写入工程文件。
- 可用同名 MSBuild 属性或环境变量覆盖：
  - `-p:Mud3SigningKeyStore=<证书路径>`
  - `-p:Mud3SigningPassFile=<密码文件路径>`
- 证书（`*.jks`、`*.keystore`）与 `pass.txt` 不入库，已由 `.gitignore` 忽略。

## 5. 未复制项及原因

- `ZDApp\Assets-Backup\`：约 190 MB 的 `.Zl` 备份，不在 `AndroidAsset Include="Assets\**\*"` 范围内，不是编译输入。
- `ZDApp` 根目录的调试杂物：`*.log`、`*.png`、`*.py`、`applog_v14.txt`、`soak_perf.txt`、`enter.txt`、`gm_enter.txt`、`server.txt`、`gm_autologin.txt` 等；其中测试账号/调试开关属敏感信息。
- `ZirconDroidApp\autologin.txt.sample`：原文件含明文测试账号和密码，严禁入库；已从导入清单和 Git 历史中移除，并由 `.gitignore` 忽略。
- `ZirconDroidApp\AndroidHost.cs` 的 `newaccount.txt` 测试钩子：默认密码已清空为 `string.Empty`，测试密码只能由设备上的 `files/newaccount.txt` 提供。
- `SQZ\Client\Client.csproj`：Windows 桌面工程，其 `OutputPath` 会写到仓库之外，且本仓库不编译桌面客户端。
- 所有 `*.bak*` 备份文件（如 `Client\Scenes\GameScene.cs.bak-loc`、`LibraryCore\Enum.cs.bak-loc`）。
- 签名证书与 `pass.txt`（只放在仓库外 `D:\Mud3_Source\Keys`）。
- 复制范围之外的其他工程（Server、Launcher、PatchManager、LibraryEditor、Components、Tests 等）与 WB 主树。
- 注意：`ZirconDroidApp\paycode_real\`、`ZirconDroidApp\paycode_src\` 中的收款码图片，以及 `ZirconDroidApp\Assets\Data\Users.db`、`System.db` 等数据库文件已按要求入库；本仓库为公开仓库，请确认这些资源可公开，并勿提交真实用户数据或明文凭据。

## 6. 维护说明

- 本仓库与 `ZDAPP` / `SQZ` / WB 主树**无自动同步**；原目录与复制件从此各自独立演进。
- 如需重新导入（Windows PowerShell 5.1）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Import-FromSource.ps1 -Force
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Verify-Import.ps1
```

- 注意：`Import-FromSource.ps1 -Force` 会先删除本仓库内的 `ZirconDroidApp\`、`Client\`、`LibraryCore\`、`RenderingCore\` 四个目录再重新复制，**会覆盖这四个目录中的本地修改**。
- 为避免重新导入把仓库内的相对路径/签名覆盖改回源文件的绝对路径，并避免重新带入测试钩子的默认明文密码，`Import-FromSource.ps1 -Force` 会在删除前先把 `$Mud3AllowedModified`（即 `ZirconDroidApp\ZirconDroidApp.csproj` 与 `ZirconDroidApp\AndroidHost.cs`）的仓库内版本备份到临时目录，复制结束后原样恢复并逐个输出 `RESTORED_MODIFIED`。
- `Verify-Import.ps1` 逐文件比对源与复制件的 SHA256；允许与源不同的是 `ZirconDroidApp\ZirconDroidApp.csproj`（仓库内相对路径与签名属性覆盖）和 `ZirconDroidApp\AndroidHost.cs`（测试钩子默认密码脱敏）。前者断言包含 `..\Client\**\*.cs`、`..\LibraryCore\LibraryCore.csproj`、`..\RenderingCore\RenderingCore.csproj` 且不含 `Mud3_Source\Strata-Qwen-buddy` / `Mud3_Source\ZDApp`；后者断言 `_newAccountPassword = string.Empty;` 且不存在非空默认密码。断言不通过会输出 `NEEDS_MODIFICATION` 并以非 0 退出。
