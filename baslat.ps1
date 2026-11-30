$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
dotnet run --project src/PatiRota.Web --launch-profile http
exit $LASTEXITCODE
