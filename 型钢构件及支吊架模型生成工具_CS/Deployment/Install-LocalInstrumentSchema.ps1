# Preview by default. Pass -Apply and -BackupDirectory to update the workset.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SchemaDirectory,
    [string]$BackupDirectory,
    [switch]$Apply
)

$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'Install-NativeSupportEditing.ps1') -Features LocalInstruments @PSBoundParameters
