$ErrorActionPreference = "Stop"

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$version = "1.1.0"
$releaseRoot = Join-Path $projectDir "release"
$pkgName = "StageManagerWin-v$version-win-x64"
$pkgDir = Join-Path $releaseRoot $pkgName
$zipPath = Join-Path $releaseRoot "$pkgName.zip"

# 1. Build latest executable with embedded icon and manifest
& (Join-Path $projectDir "build.ps1")

# 2. Prepare clean release folder
if (Test-Path $pkgDir) { Remove-Item -Recurse -Force $pkgDir }
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
New-Item -ItemType Directory -Path $pkgDir -Force | Out-Null

Copy-Item (Join-Path $projectDir "StageManagerWin.exe") (Join-Path $pkgDir "StageManagerWin.exe")

# 3. Write README.txt
$readme = @"
StageManagerWin v$version — Windows 原生 macOS 台前调度（Stage Manager）

【核心特性】
1. 左侧 / 顶部双模式：3D 透视圆角缩略图卡片，对应位置高清壁纸羽化渐变模糊背景。
2. 原生 AppBar 独占工作区：点击任意应用最大化（□）自动避开卡片区并延伸至屏幕最底端。
3. 沉浸全屏环境：运行时自动隐藏底栏与桌面图标、使用独立虚拟桌面（仅保留桌面 1 和 2）；暂停或退出自动完整恢复。
4. 丝滑无卡顿切换：GPU 位移弹出动画、异步缩略图缓存、多应用拖拽/Shift+单击分组。

【常用操作】
- 双击运行：StageManagerWin.exe（首次启动将展示安装引导、Bug 反馈方式与快捷键冲突检测，按提示手动操作快捷键即可启动）
- 暂停 / 重新进入台前调度：默认 Ctrl + Alt + S（若冲突可在引导页或设置页一键切换其他组合键）
- 反馈 Bug / 建议：邮件至 jinchuanjin7@gmail.com 或在设置页直接打开 GitHub 反馈页面
- 切换应用：单击左侧/顶部卡片
- 合并到当前工作组：Shift + 单击卡片、点击卡片右上角 +、或向主工作区方向拖拽卡片
- 打开设置 / 切换模式 / 退出：点击卡片条胶囊按钮（⇄顶/⇄左、桌面、⚙）或右键卡片条空白处
"@
Set-Content -Path (Join-Path $pkgDir "README.txt") -Value $readme -Encoding UTF8

# 4. Write Startup install/uninstall helper scripts
$installBat = @"
@echo off
chcp 65001 >nul
set "EXE_PATH=%~dp0StageManagerWin.exe"
set "LNK_PATH=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StageManagerWin.lnk"
powershell -NoProfile -Command "`$ws = New-Object -ComObject WScript.Shell; `$s = `$ws.CreateShortcut('%LNK_PATH%'); `$s.TargetPath = '%EXE_PATH%'; `$s.WorkingDirectory = '%~dp0'; `$s.Save()"
echo 已添加 StageManagerWin 开机自启！
pause
"@
Set-Content -Path (Join-Path $pkgDir "安装开机自启.bat") -Value $installBat -Encoding UTF8

$uninstallBat = @"
@echo off
chcp 65001 >nul
set "LNK_PATH=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StageManagerWin.lnk"
if exist "%LNK_PATH%" del "%LNK_PATH%"
echo 已取消 StageManagerWin 开机自启。
pause
"@
Set-Content -Path (Join-Path $pkgDir "取消开机自启.bat") -Value $uninstallBat -Encoding UTF8

# 5. Create ZIP archive cleanly without Write-Progress
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($pkgDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$exeInfo = Get-Item (Join-Path $pkgDir "StageManagerWin.exe")
$zipInfo = Get-Item $zipPath
Write-Host ("Packaged EXE: " + $exeInfo.FullName + " (" + [Math]::Round($exeInfo.Length / 1KB, 1) + " KB)")
Write-Host ("Packaged ZIP: " + $zipInfo.FullName + " (" + [Math]::Round($zipInfo.Length / 1KB, 1) + " KB)")
