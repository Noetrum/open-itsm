#Requires -RunAsAdministrator
<#
.SYNOPSIS
Installs the Noetrum device agent, or updates it, and schedules it every four hours.
.PARAMETER Url
Noetrum's address, such as https://itsm.example.com.
.PARAMETER EnrolmentKeyFile
A file with the enrolment key. Leave it out when updating. The script doesn't delete it.
.PARAMETER Agent
The agent's program.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][uri]$Url,
    [string]$EnrolmentKeyFile,
    [string]$Agent = (Join-Path $PSScriptRoot 'noetrum-agent.exe')
)
$ErrorActionPreference = 'Stop'

$directory = Join-Path $env:ProgramFiles 'Noetrum Agent'
$program = Join-Path $directory 'noetrum-agent.exe'
Get-ScheduledTask -TaskName 'Noetrum Agent' -ErrorAction SilentlyContinue | Stop-ScheduledTask
New-Item -ItemType Directory -Path $directory -Force | Out-Null
Copy-Item -Path $Agent -Destination $program -Force

$key = if ($EnrolmentKeyFile) { (Get-Content -Path $EnrolmentKeyFile -TotalCount 1).Trim() } else { '' }
$key | & $program configure "--Noetrum:Url=$Url"
if ($LASTEXITCODE -ne 0) { throw 'The agent could not be configured.' }

$interval = New-TimeSpan -Hours 4
$triggers = @(
    New-ScheduledTaskTrigger -AtStartup
    New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval $interval
)
$task = @{
    TaskName  = 'Noetrum Agent'
    Action    = New-ScheduledTaskAction -Execute $program -Argument '--Agent:RandomDelay=00:10:00'
    Trigger   = $triggers
    Principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount
    Settings  = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 1)
}
Register-ScheduledTask @task -Force | Out-Null
