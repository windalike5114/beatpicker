param([string]$SnareFolder)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $framework=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $argsList=@('/nologo','/optimize+','/target:exe','/codepage:65001','/main:Beatpicker.Acceptance','/out:build/Acceptance.exe','/reference:build/beatpicker.exe')
    foreach($name in @('System.Core','System.Xaml','System.Windows.Forms','System.Web.Extensions','System.IO.Compression','WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes')){
        $path=Join-Path $framework "$name.dll"; if(!(Test-Path $path)){$path=Join-Path "$framework/WPF" "$name.dll"}
        $argsList+="/reference:$path"
    }

    & "$framework/csc.exe" @argsList (Resolve-Path tests/Acceptance.cs).Path
    if($LASTEXITCODE){throw 'Test compilation failed'}
    if($SnareFolder){ & ./build/Acceptance.exe build $SnareFolder }else{ & ./build/Acceptance.exe build }
    if($LASTEXITCODE){throw 'Acceptance checks failed'}
} finally { Pop-Location }



