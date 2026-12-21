@echo off
rem Usage: run.sh.bat <local-sh-file>   -- pipes the script into remote bash -s
ssh -i "%~dp0id_ed25519" -o IdentitiesOnly=yes -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile="%~dp0known_hosts" -o ConnectTimeout=10 -o ServerAliveInterval=15 qt@192.168.7.89 "bash -s" < "%~1"
exit /b %ERRORLEVEL%
