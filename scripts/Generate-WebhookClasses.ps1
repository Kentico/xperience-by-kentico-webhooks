<#
.SYNOPSIS
    Regenerates the webhook Info classes (src/Kentico.Xperience.Labs.Webhooks.Admin/Data/*Info.generated.cs)
    with the Xperience code generator.

.DESCRIPTION
    Builds DancingGoat, then runs it with --kxp-codegen --type Classes. At startup the module installer
    updates the six classes from Data/WebhooksClassColumns.cs (columns and the Code tab settings), so the
    generator reads the current definitions. Stop DancingGoat (Aspire) first: it locks the build output.

    The module code name starts with "CMS." (CMS.Integration.Labs.Webhooks), so the generator skips its
    classes outside Xperience development mode; that keeps consumer sites from generating duplicates of the
    classes this package ships. This script turns development mode on for the generator run only
    (CMSDevelopmentMode environment variable; never in appsettings). In development mode the generator
    writes "public class" instead of "public partial class", so the script adds "partial" (the
    customizations live in Data/*Info.cs partial classes) and converts line endings to LF. Nothing else
    in the generated files is changed.

.EXAMPLE
    ./scripts/Generate-WebhookClasses.ps1
    ./scripts/Generate-WebhookClasses.ps1 -NoBuild
#>
[CmdletBinding()]
param (
    # Skip the DancingGoat build (it must already include the current library code)
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'examples/DancingGoat'
$target = Join-Path $root 'src/Kentico.Xperience.Labs.Webhooks.Admin/Data'
$output = Join-Path ([IO.Path]::GetTempPath()) "kentico-labs-webhooks-codegen-$([guid]::NewGuid().ToString('N'))"
$expected = 'CallLogInfo', 'ChangeHistoryInfo', 'DeliveryInfo', 'IncomingWebhookInfo', 'OutgoingWebhookInfo', 'QueueMessageInfo'

if (-not $NoBuild) {
    dotnet build $project --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'DancingGoat build failed.' }
}

$previousMode = $env:CMSDevelopmentMode
try {
    $env:CMSDevelopmentMode = 'true'
    dotnet run --no-build --project $project -- --kxp-codegen --type Classes --include 'kenticolabswebhooks.*' --location $output --skip-confirmation
    if ($LASTEXITCODE -ne 0) { throw 'Code generation failed.' }
}
finally {
    $env:CMSDevelopmentMode = $previousMode
}

try {
    $files = @(Get-ChildItem $output -Filter '*.generated.cs' -ErrorAction SilentlyContinue)
    $names = @($files | ForEach-Object { $_.Name -replace '\.generated\.cs$', '' } | Sort-Object)
    if (Compare-Object $expected $names) {
        throw "Expected $($expected -join ', '); generated: $($names -join ', '). Did the installer run (database current, module installed)?"
    }

    foreach ($file in $files) {
        $class = $file.Name -replace '\.generated\.cs$', ''
        $text = [IO.File]::ReadAllText($file.FullName)
        $pattern = "public class $class : AbstractInfo<"
        if (([regex]::Matches($text, [regex]::Escape($pattern))).Count -ne 1) {
            throw "$($file.Name): expected one '$pattern' declaration."
        }
        $text = $text.Replace($pattern, "public partial class $class : AbstractInfo<").Replace("`r`n", "`n")
        [IO.File]::WriteAllText((Join-Path $target $file.Name), $text, [Text.UTF8Encoding]::new($false))
        Write-Host "Updated Data/$($file.Name)"
    }
}
finally {
    Remove-Item $output -Recurse -Force -ErrorAction SilentlyContinue
}
