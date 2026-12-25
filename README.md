# Mud3--小学生手搓 (IOS见分支,ipa需要自签名)
# Mud3-Android

Android 客户端（`com.strata.mud3`）的独立源码仓库。本仓库由 `D:\Mud3_Source\ZDApp` 与 Strata-Qwen 的 Zircon 源码按 Android 编译闭包建立。

## 1. 目录结构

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

## 2. 编译命令

在 Windows PowerShell 5.1 中执行以下命令构建 Release 签名 APK：

```powershell
$env:JAVA_HOME='C:\Program Files (x86)\Android\openjdk\jdk-17.0.14'; $env:ANDROID_HOME='C:\Program Files (x86)\Android\android-sdk'; dotnet build "D:\Mud3_Source\Mud3-Android\ZirconDroidApp\ZirconDroidApp.csproj" -c Release -r android-arm64 -p:AndroidPackageFormat=apk
```

产物：`ZirconDroidApp\bin\Release\net10.0-android\android-arm64\com.strata.mud3-Signed.apk`。

> 打包形态说明：上述命令会启用 .NET Android AOT，产物包含 `lib/*/libaot-*.so` 且带 v1 JAR 签名（`META-INF/*.SF` / `*.RSA`）。源工程 `ZirconDroidApp\rebuild.sh` 的旧构建命令带有 `-p:RunAOTCompilation=false -p:PublishTrimmed=false -p:EnableLLVM=false -p:AndroidEnableFastDeployment=false` 等参数；现网参照 APK 也不含 `libaot-*.so`。两者 Assets 一致（16 个文件 / 22,555,729 字节）。本仓库默认编译命令保持上述命令不变，是否改用参照包的构建参数由维护者决定。

## 3. 签名

- Release 签名默认使用仓库之外的证书 `D:\Mud3_Source\Keys\mud3-release.jks` 与密码文件 `D:\Mud3_Source\Keys\pass.txt`；密码通过 `file:` 前缀读取，不明文写入工程文件。
- 可用同名 MSBuild 属性或环境变量覆盖：
  - `-p:Mud3SigningKeyStore=<证书路径>`
  - `-p:Mud3SigningPassFile=<密码文件路径>`
- 证书（`*.jks`、`*.keystore`）与 `pass.txt` 不入库，已由 `.gitignore` 忽略。


## 4. 维护说明

- 本仓库与 `ZDAPP` / `SQZ` / WB 主树**无自动同步**；原目录与复制件从此各自独立演进。
- 如需重新导入（Windows PowerShell 5.1）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Import-FromSource.ps1 -Force
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Verify-Import.ps1
```

## 5. 测试服务

繁体测试请访问
```
www.mud3.asia
```
简体测试请访问
```
www.mud3asia.com
```



