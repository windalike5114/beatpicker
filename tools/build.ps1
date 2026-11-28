param([switch]$SkipInstaller)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $csc = Join-Path $framework 'csc.exe'
    New-Item -ItemType Directory -Force build,dist | Out-Null
    python tools/demo_kit.py build/kit.zip
    if ($LASTEXITCODE) { throw 'Demo kit failed' }
    $refs = @('System.dll','System.Core.dll','System.Xaml.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.IO.Compression.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll')
    $argsList = @('/nologo','/optimize+','/target:winexe','/platform:anycpu','/codepage:65001','/out:build/beatpicker.exe','/resource:src/Main.xaml,Beatpicker.Main.xaml','/resource:build/kit.zip,Beatpicker.Kit.zip')
    foreach ($ref in $refs) {
        $path = Join-Path $framework $ref
        if (!(Test-Path $path)) { $path = Join-Path "$framework/WPF" $ref }
        $argsList += "/reference:$path"
    }
    $sources = @(Get-ChildItem src/*.cs | ForEach-Object FullName)
    & $csc @argsList @sources
    if ($LASTEXITCODE) { throw 'App compilation failed' }
    Copy-Item -Force src/categories.tsv build/
    if (!$SkipInstaller) {
        python tools/package.py
        if ($LASTEXITCODE) { throw 'MSI packaging failed' }
    }
} finally { Pop-Location }

