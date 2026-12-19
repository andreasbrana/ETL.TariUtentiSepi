# Solo per l'account temporaneo di P1.05. Il processo padre invia il segreto
# sintetico in Base64 su una pipe anonima. Non stampare le eccezioni.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$fase = 11
try {
    $lettore = [IO.StreamReader]::new([Console]::OpenStandardInput(), [Text.Encoding]::ASCII, $true)
    $segreto = [Security.SecureString]::new()
    $fase = 12
    $dati = [Convert]::FromBase64String($lettore.ReadToEnd())
    if (!$dati.Length -or $dati.Length % 2 -ne 0) { exit 12 }
    for ($i = 0; $i -lt $dati.Length; $i += 2) {
        $segreto.AppendChar([BitConverter]::ToChar($dati, $i))
    }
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
    if ($null -ne $dati) { [Array]::Clear($dati, 0, $dati.Length) }
    if ($lettore) { $lettore.Dispose() }
    if ($segreto) { $segreto.Dispose() }
}
