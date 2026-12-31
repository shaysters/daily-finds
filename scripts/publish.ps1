# Builds a folder that runs without .NET installed, and refuses to finish if the Windows user name is in any file.
param([string]$Out = "$PSScriptRoot\..\publish\DailyFinds", [string[]]$With = @())
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
if (Test-Path "$Out\User") { throw "There is a User folder with saved finds in $Out. Move it first." }
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
dotnet publish "$root\Windows\DailyFinds.csproj" -c Release -r win-x64 --self-contained -p:DebugType=none -p:SatelliteResourceLanguages=en -o $Out --nologo -v q @With
if ($LASTEXITCODE) { throw 'The build failed.' }
Copy-Item "$root\README.md", "$root\CHANGELOG.md", "$root\LICENSE" $Out
$found = foreach ($file in Get-ChildItem $Out -Recurse -File | Where-Object { $_.Name -like 'DailyFinds*' -or $_.Name -like 'Onj*' -or $_.Extension -in '.json', '.md' }) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    foreach ($text in [Text.Encoding]::GetEncoding(28591).GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes)) { if ($text.Contains($env:USERNAME)) { $file.Name } }
}
if ($found) { throw "The Windows user name is in: $($found -join ', ')" }
'{0} files, {1:0} MB' -f (Get-ChildItem $Out -Recurse -File).Count, ((Get-ChildItem $Out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
