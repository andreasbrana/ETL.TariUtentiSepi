# Solo per l'account temporaneo di P1.05. Il processo padre invia il segreto
# sintetico in UTF-16LE su una pipe anonima. Non stampare le eccezioni.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$fase = 11
try {
    $lettore = [IO.StreamReader]::new([Console]::OpenStandardInput(), [Text.Encoding]::Unicode)
    $segreto = [Security.SecureString]::new()
    $fase = 12
    while (($c = $lettore.Read()) -ge 0) { $segreto.AppendChar([char]$c) }
    if ($segreto.Length -eq 0) { exit 12 }
    $segreto.MakeReadOnly()
    $fase = 13
    $destinazione = Join-Path $PSScriptRoot 'segreti\nuova.dpapi'
    & (Join-Path $PSScriptRoot 'Proteggi-PasswordSql.ps1') -Percorso $destinazione -Password $segreto
}
catch [UnauthorizedAccessException] { exit 21 }
catch [Security.Cryptography.CryptographicException] { exit 22 }
catch [IO.IOException] { exit 23 }
catch { exit $fase }
finally {
    if ($lettore) { $lettore.Dispose() }
    if ($segreto) { $segreto.Dispose() }
}
