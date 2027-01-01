# Tests FalCam and publishes it as one file. Usage: powershell -File tools/publish.ps1 [-To folder]
param([string]$To = "$PSScriptRoot\..\publish")
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
Push-Location $root
try {
    dotnet test Falcam.sln -c Release -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'A test failed. Nothing was published.' }
    foreach ($old in 'FalCam.exe', 'release-notes.md') { if (Test-Path "$To\$old") { Remove-Item "$To\$old" } }
    # .NET is inside, so nobody has to install anything first.
    dotnet publish src/Falcam.App -c Release -r win-x64 --self-contained true -nologo -v q -o $To `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none -p:DebugSymbols=false -p:PublishDocumentationFiles=false -p:PublishReferencesDocumentationFiles=false -p:SatelliteResourceLanguages=en
    if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }
    $exe = Get-Item "$To\FalCam.exe"
    $others = Get-ChildItem $To -File | Where-Object Name -ne 'FalCam.exe'
    if ($others) { throw "More than one file: $($others.Name -join ', ')" }
    $sha = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
    $version = $exe.VersionInfo.ProductVersion
    $notes = [IO.File]::ReadAllText("$root\docs\release-$version.md")
    if (-not $notes.Contains('@SHA256@')) { throw 'The release notes have no place for the SHA-256.' }
    [IO.File]::WriteAllText("$($exe.DirectoryName)\release-notes.md", $notes.Replace('@SHA256@', $sha))
    "$($exe.FullName)"
    "Version $version, $([math]::Round($exe.Length / 1MB)) MB"
    "SHA-256 $sha, also in release-notes.md"
}
finally { Pop-Location }
