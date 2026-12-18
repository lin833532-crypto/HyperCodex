@echo off
rem 发布跨平台自包含单文件版（无需目标机器安装 .NET）
setlocal
set ROOT=%~dp0..
set PROJ=%ROOT%\src\HyperCodex\HyperCodex.csproj

where dotnet >nul 2>&1
if errorlevel 1 (
  echo 需要 .NET 10 SDK：https://dotnet.microsoft.com/download
  exit /b 1
)

foreach %%R in (win-x64 osx-arm64 osx-x64) do (
  echo === publish %%R ===
  dotnet publish "%PROJ%" -c Release -r %%R --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false ^
    -o "%ROOT%\dist\%%R"
  del /q "%ROOT%\dist\%%R\*.pdb" 2>nul
  rem 单文件 publish 偶发漏拷 Content assets：显式补齐，保证发布包图标齐全
  if not exist "%ROOT%\dist\%%R\assets" mkdir "%ROOT%\dist\%%R\assets"
  copy /y "%ROOT%\assets\app.ico" "%ROOT%\dist\%%R\assets\app.ico" >nul
  copy /y "%ROOT%\assets\app-72.png" "%ROOT%\dist\%%R\assets\app-72.png" >nul
)

echo 产物在 dist\ 下：win-x64\HyperCodex.exe、osx-arm64\HyperCodex、osx-x64\HyperCodex
pause