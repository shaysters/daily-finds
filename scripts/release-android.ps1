# Builds the Android file that people install, signed with the key next to the project folder.
param([string]$Key = "$PSScriptRoot\..\..\DailyFinds-android-key", [string]$Tools = 'C:\AndroidDev')
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path "$PSScriptRoot\..\Android\DailyFinds.Android.csproj").Path
$Key = (Resolve-Path $Key).Path
$version = ([xml](Get-Content $project)).Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1
$env:JAVA_HOME = (Get-ChildItem "$Tools\jdk" -Directory | Select-Object -First 1).FullName
$env:DOTNET_ROOT = "$Tools\dotnet"; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DAILYFINDS_KEY = [IO.File]::ReadAllText("$Key\password.txt").Trim()
# Java cannot work in a temporary folder with a very long path.
$env:TEMP = $env:TMP = "$Tools\tmp"
& "$Tools\dotnet\dotnet.exe" build $project -c Release --no-incremental -p:DebugType=none -p:GoogleFile=none --nologo -v q "-p:AndroidSdkDirectory=$Tools\sdk" "-p:JavaSdkDirectory=$env:JAVA_HOME" `
    -p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$Key\daily-finds.keystore" -p:AndroidSigningKeyAlias=dailyfinds -p:AndroidSigningStorePass=env:DAILYFINDS_KEY -p:AndroidSigningKeyPass=env:DAILYFINDS_KEY
$env:DAILYFINDS_KEY = $null
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
# The parts are packed inside the finished file, so the user name is looked for before that.
$found = foreach ($part in Get-ChildItem "$PSScriptRoot\..\Android\obj\Release", "$PSScriptRoot\..\Android\bin\Release" -Recurse -Filter *.dll | Where-Object { $_.FullName -match 'linked|\\bin\\' }) {
    $bytes = [IO.File]::ReadAllBytes($part.FullName)
    foreach ($text in [Text.Encoding]::GetEncoding(28591).GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes)) { if ($text.Contains($env:USERNAME)) { $part.Name } }
}
if ($found) { throw "The Windows user name is in: $($found | Sort-Object -Unique)" }
$out = New-Item -ItemType Directory -Force "$PSScriptRoot\..\publish\android"
$file = Join-Path $out.FullName "DailyFinds-Android-$version.apk"
Copy-Item (Get-ChildItem "$PSScriptRoot\..\Android\bin\Release" -Recurse -Filter '*-Signed.apk' | Sort-Object LastWriteTime | Select-Object -Last 1).FullName $file -Force
$signer = & "$Tools\sdk\build-tools\36.0.0\apksigner.bat" verify --print-certs $file
if ($LASTEXITCODE -ne 0) { throw 'The signature is not right.' }
$signer | Where-Object { $_ -match 'DN|SHA-256' }
"$file, $([math]::Round((Get-Item $file).Length / 1MB)) MB"
