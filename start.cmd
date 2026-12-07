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
rem  Everything else happens inside the engine, not here: checking the rest of what
rem  this machine has, starting the page server, waiting for both halves to really
rem  answer, and opening your board. The one exception is the .NET SDK and Node,
rem  asked about just before the build - they are needed before there is an engine
rem  to check anything at all.
rem
rem  Any arguments given to this file are handed to the engine, so a script can
rem  pass --yes and never be asked a question.
rem
rem  Before any of that it asks whether the tool is already running, and hands
rem  over to it if so: no build, no second engine, just your board. A running
rem  program holds its own program file open, so compiling on top of one fails
rem  with a compiler error about a problem that is not in the code — and that
rem  message was the bug. Handing over is what Electron's own single-instance
rem  lock does, and the same courtesy the engine already extends to a page
rem  server it did not start.
rem
rem  A tool that is still starting up is told apart from one whose board has
rem  gone, because the advice differs: the first wants waiting for and the
rem  second wants restarting, and they look identical from outside.
rem
rem  Deliberately interim. The settled answer for a desktop shell is Electron,
rem  later. See docs/archive/MVP.md and issues #58 and #64.
rem ---------------------------------------------------------------------------

setlocal
cd /d "%~dp0"

set "ENGINE=src\backend\KnowledgeNetworkCode.Api"
set "OUTPUT=%CD%\%ENGINE%\bin\Debug\net10.0"
set "EXE=%OUTPUT%\KnowledgeNetworkCode.Api.exe"

rem  The address is stated rather than left to a default, because the page
rem  server forwards to exactly this one and the engine only accepts calls from
rem  exactly that one. A default that moved would break both quietly.
set "ENGINEURL=http://localhost:5000"

rem  The logs are in the engine's data folder (#538). Only the plain DataFolder
rem  environment variable is followed here; a folder moved any other way keeps
rem  its logs untidied.
set "LOGDIR=%LOCALAPPDATA%\KnowledgeNetwork-Code\logs"
if defined DataFolder set "LOGDIR=%DataFolder%\logs"
set "PAGELOG=%LOGDIR%\page-server.log"
set "ENGINELOG=%LOGDIR%\engine.log"

rem  --- Is one already running? -----------------------------------------------
rem  Asked before compiling, because compiling is the step that collides with a
rem  running copy — so any check placed after it is too late to be of use.
rem
rem  The engine is asked, rather than the address merely being poked. A poke can
rem  tell you something is listening; it cannot tell you where the board is, and
rem  that address is a setting its owner may change, so only a running engine
rem  knows it.
rem
rem  Where there is no curl this question is skipped and everything behaves as it
rem  did before. The translated message further down still catches the collision.
set "PROBE=%TEMP%\knowledgenetwork-probe.txt"
where curl.exe >nul 2>&1
if errorlevel 1 goto :compile

del "%PROBE%" >nul 2>&1
curl -s -o "%PROBE%" -m 10 "%ENGINEURL%/api/page-server/address" >nul 2>nul
set "PROBERC=%ERRORLEVEL%"

rem  7 is curl's "nothing accepted the connection", and it is the ordinary case:
rem  the address is free, so there is nothing to hand over to and this is a normal
rem  start.
if "%PROBERC%"=="7" goto :compile

rem  Anything else that stopped curl - a timeout above all - means something holds
rem  the address but will not talk. Something being there is never a reason to
rem  compile over it.
if not "%PROBERC%"=="0" goto :notanswering

rem  One line came back: a word for what is happening, then the address. Three
rem  answers rather than two, because the advice each deserves is different.
set "STATE="
set "BOARD="
for /f "usebackq tokens=1,2" %%A in ("%PROBE%") do (
  set "STATE=%%A"
  set "BOARD=%%B"
)

if "%STATE%"=="serving" goto :alreadyrunning
if "%STATE%"=="starting" goto :stillstarting
goto :boardgone

rem  Handing over rather than refusing. Nothing is rebuilt and no second engine is
rem  started; the board that is already there is simply brought up. This is what
rem  the engine already does for a page server it did not start, and what a
rem  desktop shell's single-instance lock will do for the whole tool later.
:alreadyrunning
echo.
echo The tool is already running, so this start left it alone.
echo.
if defined BOARD echo   Board          %BOARD%
echo   Engine         %ENGINEURL%
echo.
echo To restart it instead, close its window first.
echo.
if defined BOARD start "" "%BOARD%"

endlocal
exit /b 0

rem  On its way up. Deliberately not the same message as a board that has gone:
rem  waiting fixes this one, and closing the window would throw away a start that
rem  was seconds from working. It is also the likeliest moment for somebody to
rem  double-click twice, since nothing has appeared on screen yet.
:stillstarting
echo.
echo The tool is already running, but its board has not finished starting up.
echo That takes a few seconds normally - and a few minutes the first time on a
echo machine, while the browser-side dependencies install.
echo.
echo Wait a moment and start this again. Nothing needs closing.
echo.
pause
endlocal
exit /b 1

rem  Answering, but serving no board and not on its way to one.
:boardgone
echo.
echo A copy of this tool is already running, but it is serving no board - most
echo often one that was started and has since stopped.
echo.
echo Close that window - or stop KnowledgeNetworkCode.Api in Task Manager - and start again.
goto :failed

rem  Holding the address and not talking at all: a copy that has hung, or some
rem  other program that happens to use the same address.
:notanswering
echo.
echo Something is using %ENGINEURL% but is not answering.
echo That is usually a copy of this tool that has stopped responding, or another
echo program holding the same address.
echo.
echo Close it - or stop it in Task Manager - and start again.
goto :failed

rem  Built every time, so the program that runs is the source as it stands. Its
rem  output is kept rather than shown: on success it is five lines nobody reads,
rem  and on failure it is the only thing worth reading.
:compile

rem  What is on this machine is asked before anything is built, because the one
rem  program the engine cannot check for itself is the one that compiles it: without
rem  the .NET SDK the build fails here, and a compiler log is the wrong place to find
rem  out that a program is missing. The check reports and stops, and installs nothing;
rem  it carries its own execution-policy argument, because Windows PowerShell refuses
rem  to run any script without one.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-toolchain.ps1"
if errorlevel 1 goto :failed

echo.
echo Building the engine...
set "BUILDLOG=%TEMP%\knowledgenetwork-build.log"
dotnet build "%ENGINE%" --nologo -v quiet > "%BUILDLOG%" 2>&1
if not errorlevel 1 goto :launch

rem  The compiler reports a held file as an ordinary build failure, which it is
rem  not: the code is fine and something is holding the program open. Said plainly
rem  here, because a compiler log is the wrong place to find out that the tool is
rem  already open. Still reachable despite the question above, because a copy can
rem  be started in between the two, and because a machine without curl never asked.
findstr /c:"locked by" "%BUILDLOG%" >nul 2>&1
if not errorlevel 1 goto :lockedout

echo.
echo The engine did not compile.
echo.
type "%BUILDLOG%"
goto :failed

:lockedout
echo.
echo The engine could not be rebuilt, because a copy of it is still running and
echo Windows does not let the compiler overwrite a program that is in use.
echo.
echo Close the tool's window - or stop KnowledgeNetworkCode.Api in Task Manager - and
echo start again. Nothing is wrong with the code.
goto :failed

:launch

rem  The logs are tidied here and nowhere else, before anything has opened them.
rem  Nothing displays these files any more — the pane reads the live stream — so
rem  they are simply the copy you come back to afterwards, moved aside once each
rem  gets large.
if not exist "%LOGDIR%" mkdir "%LOGDIR%"
call :roll "%PAGELOG%"
call :roll "%ENGINELOG%"

where wt.exe >nul 2>&1
if errorlevel 1 goto :onewindow

wt.exe -w new --title "Engine" "%EXE%" --launch --pause-on-exit %* --urls %ENGINEURL% --environment Development --contentRoot "%OUTPUT%" ; split-pane -V --size 0.4 --title "Page server" "%EXE%" --watch-page-server %ENGINEURL%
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

"%EXE%" %*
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
