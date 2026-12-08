@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

:: ==================== 配置区（按本机实际路径修改） ====================
:: 骑砍2游戏 Modules 目录（末尾不要加反斜杠）
set "GAME_MODULES_DIR=C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules"
set "MOD_NAME=EasternAutocracy"
set "BUILD_BAT=build_dll.bat"
:: 是否在复制前自动执行 git pull（1=开启，0=关闭）
set "DO_GIT_PULL=0"
:: =====================================================================

set "MOD_SRC=%~dp0"
if "%MOD_SRC:~-1%"=="\" set "MOD_SRC=%MOD_SRC:~0,-1%"
set "MOD_DST=%GAME_MODULES_DIR%\%MOD_NAME%"

echo [检查] 检查游戏进程是否占用 DLL...
tasklist /FI "IMAGENAME eq Bannerlord.exe" 2>nul | find /I "Bannerlord.exe" >nul
if not errorlevel 1 (
    echo [错误] 检测到 Bannerlord.exe 正在运行，请先关闭游戏再覆盖与编译！
    goto :end_fail
)
tasklist /FI "IMAGENAME eq BannerlordLauncher.exe" 2>nul | find /I "BannerlordLauncher.exe" >nul
if not errorlevel 1 (
    echo [错误] 检测到 BannerlordLauncher.exe 正在运行，请先关闭启动器！
    goto :end_fail
)

if not exist "%GAME_MODULES_DIR%" (
    echo [错误] 游戏 Modules 目录不存在：%GAME_MODULES_DIR%
    goto :end_fail
)

if "%DO_GIT_PULL%"=="1" (
    echo [Git] 正在拉取最新代码...
    pushd "%MOD_SRC%"
    git pull
    set "GIT_ERR=!errorlevel!"
    popd
    if not "!GIT_ERR!"=="0" (
        echo [错误] git pull 失败！
        goto :end_fail
    )
)

echo [复制] %MOD_SRC% -^> %MOD_DST%
robocopy "%MOD_SRC%" "%MOD_DST%" /MIR /XD .git .github .vs obj /XF .gitignore *.user deploy_to_game.bat /NFL /NDL /NP /R:2 /W:1
if errorlevel 8 (
    echo [错误] 文件复制失败（robocopy 错误码 !errorlevel!）！
    goto :end_fail
)

if not exist "%MOD_DST%\%BUILD_BAT%" (
    echo [警告] 未找到编译脚本：%MOD_DST%\%BUILD_BAT%，跳过编译。
    goto :end_ok
)

echo [编译] 正在运行 %MOD_DST%\%BUILD_BAT% ...
pushd "%MOD_DST%"
call "%BUILD_BAT%" --nopause
set "BUILD_ERR=!errorlevel!"
popd

if not "!BUILD_ERR!"=="0" (
    echo [错误] 编译失败（退出码 !BUILD_ERR!）！
    goto :end_fail
)

:end_ok
echo.
echo [完成] %MOD_NAME% 已覆盖至游戏目录并完成编译！
if /I not "%~1"=="--nopause" pause
exit /b 0

:end_fail
echo.
echo [失败] 部署流程已中止，请检查上方错误信息。
if /I not "%~1"=="--nopause" pause
exit /b 1
