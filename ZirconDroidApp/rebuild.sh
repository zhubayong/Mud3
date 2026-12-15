#!/bin/sh
# incremental build + install + restart; usage: sh rebuild.sh LOGNAME
# 工程目录按脚本自身位置推导：整棵树换盘/改名都不用再改脚本（2026-12-07 由 E: 迁到 D:）。
DIR=$(cd "$(dirname "$0")" && pwd)
LOG="$DIR/$1.log"
cd "$DIR" || exit 1

export JAVA_HOME="C:/Program Files (x86)/Android/openjdk/jdk-17.0.14"
export PATH="$JAVA_HOME/bin:$PATH"

dotnet build ZirconDroidApp.csproj -c Release -t:SignAndroidPackage -p:RunAOTCompilation=false -p:PublishTrimmed=false -p:EnableLLVM=false -p:AndroidEnableFastDeployment=false -p:AndroidEnableMarshalMethods=false -m:1 > "$LOG" 2>&1
echo "BUILD_EXIT=$?"
grep -E " error " "$LOG" | sort -u | head -8

ADB="C:/PROGRA~2/Android/android-sdk/platform-tools/adb.exe"
if ! grep -q " 0 个错误" "$LOG"; then
  echo "BUILD FAILED - 见 $LOG"
  exit 1
fi

# 没有设备就别碰 adb：手边没开模拟器时安装/重启这几步会让脚本看起来"卡住"。
if ! "$ADB" devices 2>/dev/null | grep -qE "^(emulator-[0-9]+|([0-9]{1,3}\.){3}[0-9]{1,3}:[0-9]+)\s+device"; then
  echo "NO_DEVICE - 已出包，跳过安装：$DIR/bin/Release/net10.0-android/com.strata.mud3-Signed.apk"
  exit 0
fi

"$ADB" install -r -d "$DIR/bin/Release/net10.0-android/com.strata.mud3-Signed.apk" 2>&1 | tail -1
"$ADB" reverse tcp:8765 tcp:8765; "$ADB" reverse tcp:9540 tcp:9540
"$ADB" shell am force-stop com.strata.mud3; sleep 2; "$ADB" logcat -c
"$ADB" shell am start -n com.strata.mud3/crc642bbfb4b7b568b982.MainActivity >/dev/null 2>&1; echo RESTARTED
