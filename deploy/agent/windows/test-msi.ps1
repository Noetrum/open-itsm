#Requires -RunAsAdministrator
<#
.SYNOPSIS
Installs, runs, updates and removes the device agent on this computer, checking each step. Meant for CI and test machines.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Old, [Parameter(Mandatory)][string]$New)
$ErrorActionPreference = 'Stop'

$program = Join-Path $env:ProgramFiles 'Noetrum Agent\noetrum-agent.exe'
$settings = Join-Path $env:ProgramData 'Noetrum Agent\settings.json'
$log = Join-Path ([IO.Path]::GetTempPath()) 'noetrum-agent-msi.log'

function Assert([bool]$Condition, [string]$Message) { if (-not $Condition) { throw "Expected: $Message" } }

function Invoke-Installer([string]$Action, [string]$Package) {
    $process = Start-Process msiexec -ArgumentList "$Action `"$((Resolve-Path $Package).Path)`" /qn /norestart /l*v `"$log`"" -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        Get-Content $log -Tail 200 | Out-Host
        throw "msiexec $Action $Package ended with $($process.ExitCode)."
    }
}

function Get-Task { Get-ScheduledTask -TaskName 'Noetrum Agent' -ErrorAction SilentlyContinue }

Assert (-not (Test-Path $program) -and -not (Get-Task)) 'the agent not to be installed yet'

Invoke-Installer '/i' $Old
$files = (Get-ChildItem (Split-Path $program) -ErrorAction SilentlyContinue).Name | Sort-Object
$expected = 'dotnet-license.txt', 'dotnet-third-party-notices.txt', 'license.txt', 'noetrum-agent.exe', 'task.xml'
Assert (($files -join ', ') -eq ($expected -join ', ')) "the installer to add $($expected -join ', '), not $($files -join ', ')"
$task = Get-Task
Assert ($null -ne $task) 'the installer to add the scheduled task'
Assert ($task.Principal.UserId -in 'SYSTEM', 'S-1-5-18') 'the task to run as SYSTEM'
Assert ($task.Actions[0].Execute.Trim('"') -eq '%ProgramFiles%\Noetrum Agent\noetrum-agent.exe') 'the task to run the installed program'

& $program --Agent:DryRun=true --Noetrum:Url=https://itsm.example.com
Assert ($LASTEXITCODE -eq 0) 'a dry run to work'
'' | & $program configure --Noetrum:Url=https://itsm.example.com
Assert ($LASTEXITCODE -eq 0 -and (Test-Path $settings)) 'configure to save the settings'

Invoke-Installer '/i' $New
Assert ((Get-Item $program).VersionInfo.ProductVersion.StartsWith('0.0.2')) 'the update to replace the program'
Assert ($null -ne (Get-Task)) 'the update to keep the task'
Assert (Test-Path $settings) 'the update to keep the settings'

Invoke-Installer '/x' $New
Assert (-not (Test-Path $program)) 'uninstalling to remove the program'
Assert (-not (Get-Task)) 'uninstalling to remove the task'
Assert (Test-Path $settings) 'uninstalling to leave the settings'
Write-Host 'Install, run, update and uninstall all worked.'
