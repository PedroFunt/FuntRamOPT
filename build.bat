@echo off
setlocal
echo ============================================================
echo   Compilando RamOPT v1.1 (CMD Terminal Memory Optimizer x64)
echo ============================================================

set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [ERRO] Compilador csc.exe 64-bit nao encontrado no sistema.
    exit /b 1
)

echo Usando compilador: %CSC%

"%CSC%" /optimize+ /platform:x64 /target:winexe /win32manifest:app.manifest /win32icon:app.ico /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:RamOPT.exe AssemblyInfo.cs NativeMethods.cs AudioShield.cs StartupManager.cs GameDetector.cs MemoryEngine.cs Settings.cs UIControls.cs ExceptionsForm.cs ShieldedGamesForm.cs MainForm.cs Program.cs

if %ERRORLEVEL% equ 0 (
    echo ============================================================
    echo   [SUCESSO] RamOPT.exe v1.1 compilado com sucesso!
    echo ============================================================
) else (
    echo [ERRO] Falha durante a compilacao.
    exit /b 1
)
