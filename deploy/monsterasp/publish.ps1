param(
    [Parameter(Mandatory)]
    [string] $PublishDirectory
)

$ErrorActionPreference = 'Stop'

foreach ($name in @('SERVER_COMPUTER_NAME', 'WEBSITE_NAME', 'SERVER_USERNAME', 'SERVER_PASSWORD', 'CEMS_SQL_CONNECTION')) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Set the $name secret in the GitHub production environment."
    }
}

$destination = [Uri] $env:SERVER_COMPUTER_NAME
if (!$destination.IsAbsoluteUri -or $destination.Scheme -ne 'https' -or $destination.AbsolutePath -ne '/' -or
    $destination.Query -or $destination.Fragment -or $destination.UserInfo) {
    throw 'SERVER_COMPUTER_NAME must be the HTTPS Server value from the MonsterASP.NET Deploy page.'
}
if ([bool] $env:CEMS_ADMIN_EMAIL -ne [bool] $env:CEMS_ADMIN_PASSWORD) {
    throw 'Set both CEMS_ADMIN_EMAIL and CEMS_ADMIN_PASSWORD for initial setup, or omit both.'
}

$publishPath = (Resolve-Path -LiteralPath $PublishDirectory).Path
$configPath = Join-Path $publishPath 'web.config'
$config = [xml] (Get-Content -LiteralPath $configPath -Raw)
$hostSettings = $config.SelectSingleNode('//aspNetCore')
if (!$hostSettings) {
    throw 'Could not find the ASP.NET Core IIS settings in the published web.config.'
}
$variables = $hostSettings.SelectSingleNode('environmentVariables')
if (!$variables) {
    $variables = $hostSettings.AppendChild($config.CreateElement('environmentVariables'))
}
$settings = @{
    'ConnectionStrings__CampusSqlServer' = $env:CEMS_SQL_CONNECTION
    'Campus__AdminEmail' = $env:CEMS_ADMIN_EMAIL
    'Campus__AdminPassword' = $env:CEMS_ADMIN_PASSWORD
}
foreach ($entry in $settings.GetEnumerator()) {
    if (![string]::IsNullOrWhiteSpace($entry.Value)) {
        $node = $config.CreateElement('environmentVariable')
        $node.SetAttribute('name', $entry.Key)
        $node.SetAttribute('value', $entry.Value)
        [void] $variables.AppendChild($node)
    }
}
$config.Save($configPath)

$msdeploy = Join-Path ${env:ProgramFiles(x86)} 'IIS\Microsoft Web Deploy V3\msdeploy.exe'
if (!(Test-Path -LiteralPath $msdeploy)) {
    throw 'Microsoft Web Deploy is missing from this Windows runner.'
}

function Format-DeployValue([string] $value) {
    return "'" + $value.Replace("'", "''") + "'"
}

$site = [Uri]::EscapeDataString($env:WEBSITE_NAME)
$endpoint = "$($destination.GetLeftPart([UriPartial]::Authority))/msdeploy.axd?site=$site"
$remote = @(
    "contentPath=$(Format-DeployValue $env:WEBSITE_NAME)"
    "computerName=$(Format-DeployValue $endpoint)"
    "username=$(Format-DeployValue $env:SERVER_USERNAME)"
    "password=$(Format-DeployValue $env:SERVER_PASSWORD)"
    "authType=Basic"
) -join ','

& $msdeploy '-verb:sync' "-source:contentPath=$(Format-DeployValue $publishPath)" "-dest:$remote" `
    '-enableRule:AppOffline' '-enableRule:DoNotDeleteRule'
if ($LASTEXITCODE -ne 0) {
    throw "Web Deploy failed with exit code $LASTEXITCODE."
}
