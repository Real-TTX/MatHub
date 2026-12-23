@echo off
rem Windows runs this as SYSTEM at the end of its setup, before the first sign-in
powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\vm\setup.ps1 > C:\vm\setup.log 2>&1
