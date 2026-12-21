@echo off
setlocal
set "SSH_ASKPASS=%~dp0askpass.bat"
set "SSH_ASKPASS_REQUIRE=force"
set "DISPLAY=:0"
ssh -o StrictHostKeyChecking=accept-new -o UserKnownHostsFile="%~dp0known_hosts" -o PreferredAuthentications=password -o PubkeyAuthentication=no -o NumberOfPasswordPrompts=1 -o ConnectTimeout=10 -o ServerAliveInterval=15 qt@192.168.7.89 %*
exit /b %ERRORLEVEL%
