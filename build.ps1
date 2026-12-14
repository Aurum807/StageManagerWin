$ErrorActionPreference = "Stop"

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

$outExe = Join-Path $projectDir "StageManagerWin.exe"
$manifest = Join-Path $projectDir "app.manifest"
$iconFile = Join-Path $projectDir "app.ico"

if (-not (Test-Path $iconFile)) {
    & (Join-Path $projectDir "make-icon.ps1")
}

$sources = @(
    (Join-Path $projectDir "AssemblyInfo.cs"),
    (Join-Path $projectDir "AppSettings.cs"),
    (Join-Path $projectDir "NativeMethods.cs"),
    (Join-Path $projectDir "WallpaperHelper.cs"),
    (Join-Path $projectDir "DesktopEnvironmentManager.cs"),
    (Join-Path $projectDir "WindowModels.cs"),
    (Join-Path $projectDir "StageController.cs"),
    (Join-Path $projectDir "StageCardControl.cs"),
    (Join-Path $projectDir "AppLauncherHelper.cs"),
    (Join-Path $projectDir "LaunchpadCardControl.cs"),
    (Join-Path $projectDir "LaunchpadWindow.cs"),
    (Join-Path $projectDir "StageStripWindow.cs"),
    (Join-Path $projectDir "OnboardingWindow.cs"),
    (Join-Path $projectDir "SettingsWindow.cs"),
    (Join-Path $projectDir "Program.cs")
)

$args = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/win32manifest:$manifest",
    "/win32icon:$iconFile",
    "/out:$outExe",
    "/r:$wpfDir\PresentationCore.dll",
    "/r:$wpfDir\PresentationFramework.dll",
    "/r:$wpfDir\WindowsBase.dll",
    "/r:$fxDir\System.Xaml.dll",
    "/r:$fxDir\System.Drawing.dll",
    "/r:$fxDir\System.Windows.Forms.dll",
    "/r:$fxDir\System.Web.Extensions.dll",
    "/r:$fxDir\System.Core.dll"
) + $sources

Write-Host "Compiling StageManagerWin.exe..."
& $csc @args

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Build succeeded: $outExe"
