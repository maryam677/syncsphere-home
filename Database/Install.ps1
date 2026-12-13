# Run from PowerShell under the same Windows account as both applications.
[CmdletBinding()]
param([ValidatePattern('^[A-Za-z][A-Za-z0-9_]{0,62}$')][string]$Database = 'SmartHomeDB')
$ErrorActionPreference = 'Stop'
if ($Database -in 'master','model','msdb','tempdb') { throw 'Choose an application database name.' }
$server = '(localdb)\MSSQLLocalDB'
if ('MSSQLLocalDB' -notin (sqllocaldb info)) {
    if ($LASTEXITCODE) { throw 'Cannot enumerate LocalDB instances.' }
    sqllocaldb create MSSQLLocalDB
    if ($LASTEXITCODE) { throw 'Cannot create the default LocalDB instance.' }
}
sqllocaldb start MSSQLLocalDB
if ($LASTEXITCODE) { throw 'Cannot start LocalDB. Check the Windows account and instance configuration.' }

$exists = sqlcmd -S $server -E -b -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT IIF(DB_ID(N'$Database') IS NULL,0,1)"
if ($LASTEXITCODE) { throw 'LocalDB connection failed.' }
if ($exists -eq '0') {
    # A competing CREATE fails the batch with -b before any schema or seed writes.
    $script = [IO.File]::ReadAllText("$PSScriptRoot\SmartHomeDB_Complete.sql")
    $file = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($file, $script.Replace('[SmartHomeDB]', "[$Database]"), [Text.Encoding]::Unicode)
        sqlcmd -S $server -E -b -d master -i $file
        if ($LASTEXITCODE) { throw 'Installation failed. Inspect the first SQL error before retrying.' }
    } finally { Remove-Item -LiteralPath $file }
} else {
    Write-Host "Preserving existing database $Database. Checking schema only."
}
sqlcmd -S $server -E -b -d $Database -Q @"
SET NOCOUNT ON;
IF EXISTS (SELECT 1 FROM (VALUES ('Users'),('Rooms'),('Devices'),('Routines'),('EnergyReadings'),
 ('Notifications'),('SecurityEvents'),('LightingSettings')) T(Name)
 WHERE OBJECT_ID('dbo.'+Name,'U') IS NULL)
 THROW 51000, 'Incomplete schema. Inspect the installation before continuing.', 1;
SELECT DB_NAME() AS InstalledDatabase, COUNT(*) AS Tables FROM sys.tables;
"@
if ($LASTEXITCODE) { throw 'Database verification failed.' }
