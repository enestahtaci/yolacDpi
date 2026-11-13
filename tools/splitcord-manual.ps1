#Requires -RunAsAdministrator
# SplitCord DPI servisinin başlangıç türünü Otomatik → El ile yapar (servisi durdurmaz, silmez).
# Geri alma:  sc.exe config SplitCordDpiService start= auto
$log = Join-Path $PSScriptRoot '..\results\splitcord-service.log'
$r = sc.exe config SplitCordDpiService start= demand
$mode = (Get-CimInstance Win32_Service -Filter "Name='SplitCordDpiService'").StartMode
Add-Content -Path $log -Encoding utf8 -Value "$(Get-Date -Format s) config: start=demand -> $($r -join ' ') | StartMode=$mode"
