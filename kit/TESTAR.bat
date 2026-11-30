@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul
cd /d "%~dp0"
set "LOG=%~dp0resultado_teste.txt"
rem Este diagnostico fica em <pacote>\diagnostico\ e usa o motor e os modelos do proprio pacote.
for %%I in ("%~dp0..") do set "BASE=%%~fI"
set "WH=%BASE%\motor\whisper\whisper-cli.exe"
set "FF=%BASE%\motor\ffmpeg\ffmpeg.exe"
rem O motor falha com acentos no caminho do modelo: rodar dentro da pasta e usar so o nome do arquivo.
cd /d "%BASE%\modelos"
set "MOD=ggml-large-v3-turbo-q5_0.bin"
set "VAD=ggml-silero-v6.2.0.bin"

echo ============================================================
echo  DIAGNOSTICO - Transcritor
echo  Nada e instalado. Nada e enviado para a internet.
echo  Tudo fica nesta pasta. O resultado vai para:
echo  %LOG%
echo ============================================================
echo.

> "%LOG%" echo DIAGNOSTICO - %DATE% %TIME%

echo [0/5] Coletando informacoes do sistema...
>>"%LOG%" echo.
>>"%LOG%" echo ===== SISTEMA =====
ver >>"%LOG%"
reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion" /v CurrentBuild >>"%LOG%" 2>&1
reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion" /v DisplayVersion >>"%LOG%" 2>&1
reg query "HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0" /v ProcessorNameString >>"%LOG%" 2>&1
>>"%LOG%" echo Nucleos logicos: %NUMBER_OF_PROCESSORS%
powershell -NoProfile -Command "'RAM GB: ' + [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory/1GB,1); Get-CimInstance Win32_VideoController | ForEach-Object { 'GPU: ' + $_.Name }" >>"%LOG%" 2>&1
>>"%LOG%" echo Pasta do kit: %~dp0

echo [1/5] Teste do FFmpeg...
>>"%LOG%" echo.
>>"%LOG%" echo ===== TESTE 1: FFMPEG EXECUTA? =====
"%FF%" -hide_banner -version >"%TEMP%\kit_ff.txt" 2>&1
if errorlevel 1 (
  >>"%LOG%" echo FALHOU - codigo !errorlevel! ^(bloqueado por antivirus/politica?^)
  echo     FALHOU
) else (
  for /f "usebackq delims=" %%l in (`type "%TEMP%\kit_ff.txt" ^| findstr /b "ffmpeg version"`) do >>"%LOG%" echo OK - %%l
  echo     OK
)

echo [2/5] Teste do motor de transcricao (cerca de 3 a 8 minutos)...
echo     Pode usar o PC normalmente enquanto isso.
>>"%LOG%" echo.
>>"%LOG%" echo ===== TESTE 2: WHISPER EXECUTA + VELOCIDADE =====
set /a THR=%NUMBER_OF_PROCESSORS%/2
if %THR% LSS 1 set THR=1
>>"%LOG%" echo Threads: %THR%  Audio: amostra_fala_2m49s.wav
>>"%LOG%" echo Inicio: %TIME%
powershell -NoProfile -Command "$sw=[Diagnostics.Stopwatch]::StartNew(); $a='-m \"%MOD%\" -f \"%~dp0amostra_fala_2m49s.wav\" -l pt -t %THR% --vad -vm \"%VAD%\" -otxt -of \"%~dp0saida_amostra\"'; $p=Start-Process -FilePath '%WH%' -ArgumentList $a -PassThru -NoNewWindow -RedirectStandardError '%~dp0whisper_log.txt' -RedirectStandardOutput '%~dp0whisper_out.txt'; $h=$p.Handle; try{$p.PriorityClass='BelowNormal'}catch{}; $ram=0; while(-not $p.HasExited){ try{$p.Refresh(); if($p.PeakWorkingSet64 -gt $ram){$ram=$p.PeakWorkingSet64}}catch{}; Start-Sleep -Milliseconds 500 }; $p.WaitForExit(); 'Codigo de saida: ' + $p.ExitCode; 'Tempo (s): ' + [math]::Round($sw.Elapsed.TotalSeconds,1); 'Fator tempo real (audio 169 s): ' + [math]::Round($sw.Elapsed.TotalSeconds/169,2); 'RAM pico (MB): ' + [math]::Round($ram/1MB)" >>"%LOG%" 2>&1
if errorlevel 1 (
  >>"%LOG%" echo PowerShell indisponivel - rodando direto, sem medir tempo com precisao
  "%WH%" -m "%MOD%" -f "%~dp0amostra_fala_2m49s.wav" -l pt -t %THR% --vad -vm "%VAD%" -otxt -of "%~dp0saida_amostra" 2>"%~dp0whisper_log.txt"
  >>"%LOG%" echo Codigo de saida: !errorlevel!
)
>>"%LOG%" echo Fim: %TIME%
if exist "%~dp0saida_amostra.txt" (
  >>"%LOG%" echo --- Texto transcrito: ---
  type "%~dp0saida_amostra.txt" >>"%LOG%"
  echo     OK
) else (
  >>"%LOG%" echo FALHOU - nenhum texto gerado. Ultimas linhas do log:
  powershell -NoProfile -Command "Get-Content '%~dp0whisper_log.txt' -Tail 15" >>"%LOG%" 2>&1
  echo     FALHOU
)
findstr /c:"loaded CPU backend" /c:"system_info" "%~dp0whisper_log.txt" >>"%LOG%" 2>nul

echo [3/5] Microfones disponiveis...
>>"%LOG%" echo.
>>"%LOG%" echo ===== TESTE 3: DISPOSITIVOS DE AUDIO =====
"%FF%" -hide_banner -list_devices true -f dshow -i dummy 2>&1 | findstr /c:"(audio)" >>"%LOG%"
set "MIC="
"%FF%" -hide_banner -list_devices true -f dshow -i dummy 2>&1 | findstr /c:"(audio)" > "%TEMP%\kit_mics.txt"
for /f usebackq^ tokens^=2^ delims^=^" %%a in ("%TEMP%\kit_mics.txt") do if not defined MIC set "MIC=%%a"

echo [4/5] Teste do microfone
if /i "%~1"=="auto" goto teams
>>"%LOG%" echo.
>>"%LOG%" echo ===== TESTE 4: GRAVAR MICROFONE (10 s) =====
if not defined MIC (
  >>"%LOG%" echo Nenhum microfone encontrado ^(ou acesso bloqueado^)
  echo     Nenhum microfone encontrado.
  goto teams
)
>>"%LOG%" echo Microfone: !MIC!
echo.
echo     Microfone: !MIC!
echo     Quando apertar uma tecla, FALE durante 10 segundos.
echo     Sugestao: "Teste do transcritor, um dois tres, reuniao de quinta-feira."
if /i not "%~1"=="auto" pause >nul
echo     Gravando... fale agora!
"%FF%" -hide_banner -loglevel error -y -f dshow -i audio="!MIC!" -t 10 -ac 1 -ar 16000 "%~dp0teste_mic.wav" 2>>"%LOG%"
if exist "%~dp0teste_mic.wav" (
  echo     Gravado. Transcrevendo...
  "%WH%" -m "%MOD%" -f "%~dp0teste_mic.wav" -l pt -t %THR% --vad -vm "%VAD%" -otxt -of "%~dp0saida_mic" 2>nul >nul
  >>"%LOG%" echo Gravacao OK. Texto:
  if exist "%~dp0saida_mic.txt" (type "%~dp0saida_mic.txt" >>"%LOG%") else (>>"%LOG%" echo ^(sem texto - talvez silencio ou microfone mudo^))
) else (
  >>"%LOG%" echo FALHOU - nao gravou ^(permissao de microfone bloqueada pela politica?^)
  echo     FALHOU
)

:teams
echo [5/5] Processos do Teams (para planejar a captura do audio da chamada)...
>>"%LOG%" echo.
>>"%LOG%" echo ===== TESTE 5: PROCESSOS DO TEAMS =====
>>"%LOG%" echo (Rode este kit COM o Teams aberto, de preferencia durante uma chamada de teste)
tasklist /fi "imagename eq ms-teams.exe" >>"%LOG%" 2>&1
tasklist /fi "imagename eq Teams.exe" >>"%LOG%" 2>&1
tasklist /fi "imagename eq msedgewebview2.exe" /fo csv /nh 2>nul | find /c "msedgewebview2" >"%TEMP%\kit_wv.txt"
set /p WV=<"%TEMP%\kit_wv.txt"
>>"%LOG%" echo Processos msedgewebview2 abertos: %WV%

echo.
echo ============================================================
echo  Terminado! Traga o arquivo resultado_teste.txt
echo  (ele NAO contem audio; contem so o texto dos testes)
echo ============================================================
if /i "%~1"=="auto" exit /b 0
start "" notepad "%LOG%"
pause
