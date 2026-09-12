@echo off
rem ---------------------------------------------------------------------------
rem  Start the whole tool. Double-click this file.
rem
rem  Where there is Windows Terminal, this opens one window divided into two
rem  panes: the engine on the left, the page server's output on the right. Both
rem  are real terminal panes, so each scrolls, selects and searches on its own —
rem  which is the entire reason for not drawing a split view ourselves.
rem
rem  The right pane does not run the page server itself. The engine owns it, so
rem  that Windows can guarantee the two are torn down together, and only its
rem  owner can hear it. So the right pane is this same program in its other
rem  role: it connects to the engine and prints what the page server is saying,
rem  as it says it. Nothing is stored on the way, so the pane shows this session
rem  and no other.
rem
rem  Everything else happens inside the engine, not here: checking what this
rem  machine has, starting the page server, waiting for both halves to really
rem  answer, and opening your board.
rem
rem  Deliberately interim. The settled answer for a desktop shell is Electron,
rem  later. See docs/MVP.md and issue #58.
rem ---------------------------------------------------------------------------

setlocal
cd /d "%~dp0"

set "ENGINE=src\backend\KnowledgeNetwork.Api"
set "OUTPUT=%CD%\%ENGINE%\bin\Debug\net10.0"
set "EXE=%OUTPUT%\KnowledgeNetwork.Api.exe"

rem  The address is stated rather than left to a default, because the page
rem  server forwards to exactly this one and the engine only accepts calls from
rem  exactly that one. A default that moved would break both quietly.
set "ENGINEURL=http://localhost:5000"

set "LOGDIR=%LOCALAPPDATA%\KnowledgeNetwork-Code\logs"
set "PAGELOG=%LOGDIR%\page-server.log"
set "ENGINELOG=%LOGDIR%\engine.log"

rem  Built every time, so the program that runs is the source as it stands. Its
rem  output is kept rather than shown: on success it is five lines nobody reads,
rem  and on failure it is the only thing worth reading.
echo.
echo Building the engine...
set "BUILDLOG=%TEMP%\knowledgenetwork-build.log"
dotnet build "%ENGINE%" --nologo -v quiet > "%BUILDLOG%" 2>&1
if errorlevel 1 (
  echo.
  echo The engine did not compile.
  echo.
  type "%BUILDLOG%"
  goto :failed
)

rem  The logs are tidied here and nowhere else, before anything has opened them.
rem  Nothing displays these files any more — the pane reads the live stream — so
rem  they are simply the copy you come back to afterwards, moved aside once each
rem  gets large.
if not exist "%LOGDIR%" mkdir "%LOGDIR%"
call :roll "%PAGELOG%"
call :roll "%ENGINELOG%"

where wt.exe >nul 2>&1
if errorlevel 1 goto :onewindow

wt.exe -w new --title "Engine" "%EXE%" --launch --pause-on-exit --urls %ENGINEURL% --environment Development --contentRoot "%OUTPUT%" ; split-pane -V --size 0.4 --title "Page server" "%EXE%" --watch-page-server %ENGINEURL%
if errorlevel 1 goto :onewindow

endlocal
exit /b 0

rem ---------------------------------------------------------------------------
rem  No Windows Terminal on this machine: one window, both halves' output mixed
rem  into it. Less pleasant to read, which is exactly why it is the fallback.
rem ---------------------------------------------------------------------------
:onewindow
set "ASPNETCORE_URLS=%ENGINEURL%"
set "ASPNETCORE_ENVIRONMENT=Development"
set "ASPNETCORE_CONTENTROOT=%OUTPUT%"
set "KN_LAUNCH=1"
set "KN_ECHO_PAGE_SERVER=1"

"%EXE%"
if errorlevel 1 goto :failed

endlocal
exit /b 0

rem  Moves a log aside once it gets large, keeping one previous file. Capped
rem  rather than rotated by date: this is the tool's own health, read within
rem  minutes of something going wrong, and a month of it is of no use to anybody.
:roll
if not exist %1 goto :eof
for %%I in (%1) do if %%~zI GTR 5000000 move /y %1 "%~1.previous" > nul
goto :eof

:failed
echo.
echo It stopped. The reason should be printed above.
echo.
pause
endlocal
exit /b 1
