param([switch]$Test,[switch]$CoreOnly,[switch]$TestPad,[switch]$Isolated)
$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio with MSBuild and .NET desktop development is required.' }
$vs = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
if (!$vs) { throw 'MSBuild not found.' }
$bin = Join-Path $vs 'MSBuild\Current\Bin'
Push-Location $PSScriptRoot
try {
    if (!(Test-Path -LiteralPath 'src\ZhiMo.ico')) { & .\make-icon.ps1 }
    & (Join-Path $bin 'MSBuild.exe') ZhiMo.csproj /nologo /v:minimal /t:Rebuild /p:Configuration=Release
    if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)." }
    if ($Isolated) {
        & (Join-Path $bin 'MSBuild.exe') ZhiMo.csproj /nologo /v:minimal /t:Rebuild /p:Configuration=Release /p:IsolatedTest=true
        if ($LASTEXITCODE) { throw "Isolated test build failed ($LASTEXITCODE)." }
        & .\build\isolated\bin\ZhiMo.Isolated.exe
        if ($LASTEXITCODE) { throw "Isolated checks failed ($LASTEXITCODE)." }
    }
    if ($TestPad) {
        & (Join-Path $bin 'Roslyn\csc.exe') /nologo /platform:x64 /target:winexe /define:INTERACTIVE_TARGET /out:build\bin\ZhiMo.TestPad.exe /r:System.Drawing.dll /r:System.Windows.Forms.dll /win32manifest:src\app.manifest tests\TestPad.cs
        if ($LASTEXITCODE) { throw "Test pad compilation failed ($LASTEXITCODE)." }
    }
    if ($Test -or $CoreOnly) {
        $wpf = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\WPF'
        & (Join-Path $bin 'Roslyn\csc.exe') /nologo /platform:x64 /target:exe /out:build\bin\ZhiMo.Tests.exe /r:build\bin\ZhiMo.exe "/r:$wpf\WindowsBase.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\PresentationFramework.dll" /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32manifest:src\app.manifest tests\*.cs
        if ($LASTEXITCODE) { throw "Test compilation failed ($LASTEXITCODE)." }
        if ($CoreOnly) { & .\build\bin\ZhiMo.Tests.exe --core }
        else { & .\build\bin\ZhiMo.Tests.exe }
        if ($LASTEXITCODE) { throw "Tests failed ($LASTEXITCODE)." }
    }
} finally { Pop-Location }
