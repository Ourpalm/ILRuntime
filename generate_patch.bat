@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet build --framework net8.0 -c Release HotfixAOT/ || goto failed
dotnet build --framework net8.0 -c Release_Patched HotfixAOT/ || goto failed
call :generate Release Patched || goto failed
call :generate Release_Neo Patched_Neo || goto failed
popd
exit /b 0

:generate
dotnet build --framework net8.0 -c %1 PatchTool/ || exit /b 1
if not exist "HotfixAOT\%2" mkdir "HotfixAOT\%2" || exit /b 1
set "tool=PatchTool\bin\%1\net8.0\PatchTool.exe"
set "base=HotfixAOT\%2\HotfixAOT"
"%tool%" -i -h "%base%.hash" -o "%base%.dll" HotfixAOT\bin\Release\net8.0\HotfixAOT.dll || exit /b 1
"%tool%" -p -o "%base%.patch" "%base%.hash" HotfixAOT\bin\Release_Patched\net8.0\HotfixAOT.dll || exit /b 1
exit /b 0

:failed
popd
exit /b 1
