#Requires -Version 5.1
# Solo per amministratori. Nessuna lettura dell'INI o delle credenziali ETL.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$File,
    [Parameter(Mandatory)][guid]$IdEsecuzione,
    [Parameter(Mandatory)][string]$Server,
    [Parameter(Mandatory)][string]$IstanzaAttesa,
    [Parameter(Mandatory)][string]$Database,
    [switch]$Applica
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$nomeAtteso = $IdEsecuzione.ToString('D') + '.json'
$elemento = Get-Item -LiteralPath $File
if ($IdEsecuzione -eq [guid]::Empty -or $elemento.Name -ine $nomeAtteso -or
    $elemento.PSIsContainer -or $elemento.Length -gt 4096) {
    throw 'File locale o GUID non valido.'
}
$json = [IO.File]::ReadAllText($elemento.FullName, [Text.UTF8Encoding]::new($false, $true))
try { $scheda = ConvertFrom-Json -InputObject $json }
catch { throw 'Formato JSON non valido.' }
if ($scheda.id_esecuzione -ine $IdEsecuzione.ToString('D') -or $scheda.codice -ne 1) {
    throw 'GUID o codice della scheda non coerente.'
}

$opzioni = [System.Data.SqlClient.SqlConnectionStringBuilder]::new()
$opzioni['Data Source'] = $Server
$opzioni['Initial Catalog'] = $Database
$opzioni['Integrated Security'] = $true
$opzioni['Encrypt'] = $true
$opzioni['TrustServerCertificate'] = $false
$opzioni['Connect Timeout'] = 5
$opzioni['ConnectRetryCount'] = 0
$opzioni['Pooling'] = $false
$opzioni['Enlist'] = $false
$connessione = [System.Data.SqlClient.SqlConnection]::new($opzioni.ConnectionString)
try {
    $connessione.Open()
    $verifica = $connessione.CreateCommand()
    $verifica.CommandTimeout = 5
    $verifica.CommandText = "SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')), DB_NAME()"
    $lettore = $verifica.ExecuteReader()
    try {
        if (-not $lettore.Read() -or $lettore.GetString(0) -ine $IstanzaAttesa -or
            $lettore.GetString(1) -cne $Database) {
            throw 'Istanza o database non corrispondente alla destinazione attesa.'
        }
    } finally { $lettore.Dispose() }
    $verifica.CommandText = @'
SELECT CASE WHEN codice IS NULL THEN 'aperto' ELSE 'concluso' END
FROM tari_utenti_sepi.UTENTI_ESECUZIONI WHERE id_esecuzione = @id
'@
    $verifica.Parameters.Add('@id', [Data.SqlDbType]::UniqueIdentifier).Value = $IdEsecuzione
    $stato = $verifica.ExecuteScalar()
    if ($null -eq $stato) { $stato = 'assente' }
    Write-Output "Istanza $IstanzaAttesa | database $Database | GUID $IdEsecuzione | tentativo $stato"
    if (-not $Applica) {
        Write-Output 'Verifica senza scritture. Per il recupero usare -Applica.'
        return
    }

    # Il controllo dei conflitti e la scrittura avvengono insieme sul server.
    $comando = $connessione.CreateCommand()
    $comando.CommandTimeout = 5
    $comando.CommandType = [Data.CommandType]::StoredProcedure
    $comando.CommandText = 'tari_utenti_sepi.RegistraEsecuzione'
    $comando.Parameters.Add('@scheda', [Data.SqlDbType]::NVarChar, -1).Value = $json
    $comando.Parameters.Add('@ripristino', [Data.SqlDbType]::Bit).Value = $true
    $comando.Parameters.Add('@idAtteso', [Data.SqlDbType]::UniqueIdentifier).Value = $IdEsecuzione
    if ($comando.ExecuteScalar() -ne 1) { throw 'Esito non confermato.' }
    Write-Output 'Esito presente e verificato. File locale conservato.'
} finally {
    $connessione.Dispose()
}
