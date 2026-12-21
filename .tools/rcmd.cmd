@echo off
rem Usage: rcmd.cmd <base64-of-bash-script>
rem Runs the decoded script on 192.168.7.89 as user qt over SSH key auth.
ssh -i "%~dp0id_ed25519" -o IdentitiesOnly=yes -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile="%~dp0known_hosts" -o ConnectTimeout=10 -o ServerAliveInterval=15 qt@192.168.7.89 "echo %~1 | base64 -d | bash -s"
exit /b %ERRORLEVEL%
