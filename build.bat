@echo off
echo === Building Breeze for Windows (x64) ===
dotnet publish Breeze.csproj -c Release -r win-x64 --self-contained false -o dist\Breeze-win-x64
if %errorlevel% neq 0 (
    echo Build gagal! Pastikan .NET 8 SDK sudah terpasang.
    pause
    exit /b %errorlevel%
)
echo.
echo Build selesai! File aplikasi ada di: dist\Breeze-win-x64\Breeze.exe
pause
