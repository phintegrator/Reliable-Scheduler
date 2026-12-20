param()
$ErrorActionPreference = 'Stop'

$diagramDirectory = Join-Path $PSScriptRoot 'diagrams'
$d2 = (Get-Command d2 -ErrorAction Stop).Source

Get-ChildItem -LiteralPath $diagramDirectory -Filter '*.d2' -File |
    Where-Object { $_.BaseName -ne 'palette' } |
    ForEach-Object {
        & $d2 validate $_.FullName
        if ($LASTEXITCODE -ne 0) { throw "D2 validation failed: $($_.Name)" }

        & $d2 lint --motion $_.FullName
        if ($LASTEXITCODE -ne 0) { throw "D2 motion lint failed: $($_.Name)" }

        $output = Join-Path $diagramDirectory ($_.BaseName + '.svg')
        & $d2 $_.FullName $output
        if ($LASTEXITCODE -ne 0) { throw "D2 rendering failed: $($_.Name)" }
    }
