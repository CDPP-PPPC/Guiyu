param([switch]$Test,[switch]$UI)
$ErrorActionPreference='Stop'
$base=if((Split-Path -Leaf $PSScriptRoot) -eq '03开发'){Split-Path -Parent $PSScriptRoot}else{$PSScriptRoot}
Set-Location -LiteralPath $base
$env:DOTNET_CLI_HOME=Join-Path $PWD '04测试\缓存'
$env:TEMP=$env:TMP=$env:DOTNET_CLI_HOME
$env:NUGET_PACKAGES=Join-Path $env:TEMP 'packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
New-Item -ItemType Directory -Force -Path '04测试\缓存','04测试\隔离','04测试\证据'|Out-Null
dotnet publish '03开发\App\App.csproj' -c Release --self-contained false --disable-build-servers -o '发行版'
if($LASTEXITCODE){throw 'Build failed'}
if($Test){
    dotnet run --project '04测试\Checks' -c Release --disable-build-servers
    if($LASTEXITCODE){throw 'Tests failed'}
}
if($UI){
    dotnet run --project '04测试\UiChecks' -c Release --disable-build-servers
    if($LASTEXITCODE){throw 'WPF tests failed'}
}