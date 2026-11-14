@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet run --project "src\SealedGod.Viewer\SealedGod.Viewer.csproj" -c Release -- %*
set "APP_EXIT=%ERRORLEVEL%"
popd
if not "%APP_EXIT%"=="0" (
    echo.
    echo Dungeon Generator could not finish. Check the message above.
    if "%~1"=="" pause
)
exit /b %APP_EXIT%
