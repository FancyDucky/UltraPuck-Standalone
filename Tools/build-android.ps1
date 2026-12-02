# Builds the Android game into Builds/Android/UltraPuck.apk -- only when you ask for it.
# The release (Release.bat / Tools/release.ps1) builds Windows + Linux only and never runs this.
#   powershell -File Tools/build-android.ps1
#   (or double-click "Build Android.bat")
#
# Close the Unity editor first if it has this project open.
# Needs Unity 6000.6.9f1's "Android Build Support" module with its SDK & NDK and OpenJDK (Unity Hub > Installs).
# The APK is signed with this PC's Android debug key: copy it to the phone / handheld and install it
# (allow "install unknown apps"), or with a USB cable: adb install -r Builds\Android\UltraPuck.apk
# The first start after installing takes a few seconds longer (it unpacks the cards, maps and pictures).
# Env var ULTRAPUCK_ANDROID_OUT=<folder> builds somewhere else.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe'
if (!(Test-Path $unity)) { throw "Unity 6000.6.9f1 not found at $unity" }
$android = 'C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Data\PlaybackEngines\AndroidPlayer'
foreach ($part in 'SDK', 'NDK', 'OpenJDK') {
    if (!(Test-Path (Join-Path $android $part))) { throw "Unity's Android Build Support ($part) isn't installed: Unity Hub > Installs > 6000.6.9f1 > Add modules > Android Build Support (tick OpenJDK and Android SDK & NDK Tools)" }
}

$log = Join-Path $root 'build-android.log'
Write-Host "Building Ultra Puck (Android APK)... the first time takes a while (IL2CPP compiles the whole game)."
$p = Start-Process -FilePath $unity -ArgumentList @(
    '-batchmode', '-quit',
    '-projectPath', "`"$root`"",
    '-buildTarget', 'Android',
    '-executeMethod', 'UltraPuck.Editor.BuildScript.BuildAndroid',
    '-logFile', "`"$log`""
) -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "The Android build failed (exit $($p.ExitCode)); see build-android.log" }
$dir = if ($env:ULTRAPUCK_ANDROID_OUT) { $env:ULTRAPUCK_ANDROID_OUT } else { Join-Path $root 'Builds\Android' }
$apk = Join-Path $dir 'UltraPuck.apk'
Write-Host ("Done: $apk ({0:N0} MB)" -f ((Get-Item $apk).Length / 1MB))
