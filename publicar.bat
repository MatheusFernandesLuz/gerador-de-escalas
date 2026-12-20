@echo off
REM Gera o programa pronto para instalar (nao exige .NET instalado no computador de destino).
REM Requer: .NET 8 SDK (gratuito) neste computador de desenvolvimento e internet APENAS para baixar os pacotes.

dotnet publish GeradorEscalas.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
if errorlevel 1 (
  echo.
  echo Falha ao publicar.
  pause
  exit /b 1
)

echo.
echo Pronto! O programa esta em: %cd%\publish\GeradorEscalas.exe
echo Para criar o instalador (Setup), abra instalador.iss no Inno Setup (gratuito) e clique em Compile.
pause
