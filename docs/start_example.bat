@echo off
chcp 65001 >nul
set "SERVER_DIR=C:\Users\Administrator\Desktop\Server\bin\Win64_Shipping_Server"
set "LOG_PATH=%SERVER_DIR%\logs"

cd /d "%SERVER_DIR%"
if not exist "%LOG_PATH%" mkdir "%LOG_PATH%"

DedicatedCustomServer.Starter.exe ^
/dedicatedcustomserverconfigfile C:\Users\Administrator\Desktop\Server\Modules\Native\ds_config_myserver.txt ^
/LogOutputPath "%LOG_PATH%" ^
/tickrate 60 ^
_MODULES_*Native*Multiplayer*ChargeTweaks*MountedArcheryTweaks*WarmupBotsTweaks*LifestealTweaks*_MODULES_

pause