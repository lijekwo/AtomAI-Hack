@echo off
setlocal
where ollama >nul 2>nul
if errorlevel 1 (
  if not exist "%LOCALAPPDATA%\Programs\Ollama\ollama.exe" (
    winget install --id Ollama.Ollama --exact
    if errorlevel 1 goto failed
  )
  set "PATH=%LOCALAPPDATA%\Programs\Ollama;%PATH%"
)
ollama list >nul 2>nul
if errorlevel 1 (
  start "" /min ollama serve
  timeout /t 4 /nobreak >nul
)
ollama pull qwen3-vl:4b
if errorlevel 1 goto failed
echo Model ready. Open FruitTally or retry photo analysis.
pause
exit /b 0
:failed
echo Setup failed. Install Ollama from https://ollama.com/download/windows and run this script again.
pause
exit /b 1
