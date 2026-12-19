using System;
using System.Data;
using System.Data.SqlClient;

namespace ETL.TariUtentiSepi.Classi
{
    internal class Database : IDatabase
    {
        /// <summary>
        /// Campo Connessione al database.
        /// </summary>
        private SqlConnection _connessione;

        /// <summary>
        /// Prroprietà Configurazione del database.
        /// </summary>
        public Configurazione Configurazione
        {
            // Restituisce la configurazione
            get;

            // Imposta la configurazione
            set; 
        }

        /// <summary>
        /// Proprietà Connessione al database.
        /// </summary>
        public SqlConnection Connessione
        {
            // Restituisce la connessione
            get => _connessione;
        }

        /// <summary>
        /// Costruttore della classe Database.
        /// </summary>
        public Database()
        {
            // Costruttore vuoto.
        }

        /// <summary>
        /// Connette al database.
        /// </summary>
        /// <param name="errore">Messaggio di errore in caso di connessione non riuscita.</param>
        /// <exception cref="SqlException">Eccezione generata in caso di errore SQL.</exception>"
        /// <exception cref="Exception">Eccezione generata in caso di errore generico.</exception>"
        /// <returns>Restituisce 'true' se la connessione è avvenuta con successo, altrimenti 'false'.</returns>
        public bool Connette(out string errore)
        {
            // Prova a connettersi al database
            try
            {
                // Apre la connessione al database
                _connessione = Configurazione.Accesso.ApreConnessione();

                // Se gli schema previsti non sono presenti nel database
                if (!VerificaSchema(out errore))
                {
                    // Solleva un'eccezione con il relativo messaggio di errore
                    throw new ErroreProcedura("schema non disponibile");
                }

                // Se le tabelle previste non sono presenti nel database
                if (!VerificaPresenzaTabelle(out errore))
                {
                    // Solleva un'eccezione di tabelle non presenti
                    throw new ErroreProcedura(errore);
                }

                /*
                // Verifica se la struttura delle tabelle è quella prevista
                if (!VerificaStrutturaTabelle(out errore))
                {
                    // Solleva un'eccezione di struttura non valida
                    throw new Exception(errore);
                }
                */

                // Assegna come messaggio di errore una stringa nulla
                errore = null;

                // Restituisce un esito positivo
                return true;
            }
            catch (Exception causa)
            {
                // Il chiamante rilascia il database anche in errore. Conservare qui la causa
                // per la classificazione dei timeout e dei permessi, senza esporre i dati di accesso.
                string dettaglio = causa switch
                {
                    SqlException { Number: 53 } => "server non trovato",
                    SqlException { Number: 4060 } => "database non valido",
                    SqlException { Number: 18456 } => "credenziali non valide",
                    SqlException { Number: 10054 } => "errore di rete",
                    _ => ErroreProcedura.Descrive(causa)
                };
                throw new ErroreProcedura($"database non disponibile ({dettaglio})", causa);
            }
        } // Connette

        public bool LottoGiaAcquisito(string aggiornamento)
        {
            string schema = Configurazione.SchemaTari.Replace("]", "]]");
            string sql = $@"SELECT COUNT(*) FROM [{schema}].[UTENTI_AGGIORNAMENTI]
                            WHERE aggiornamento = @aggiornamento";
            using SqlCommand comando = new(sql, _connessione);
            comando.Parameters.Add("@aggiornamento", SqlDbType.Char, 8).Value = aggiornamento;

            // La chiave primaria è il codice del lotto. Un errore di lettura deve
            // risalire al chiamante senza autorizzare la sovrascrittura.
            return (int)comando.ExecuteScalar() != 0;
        }

        /// <summary>
        /// Disconnette dal database.
        /// </summary>
        /// <exception cref="SqlException">Eccezione generata in caso di errore SQL.</exception>"
        /// <exception cref="Exception">Eccezione generata in caso di errore generico.</exception>"
        public void Disconnette()
        {
            // Prova a disconnettersi dal database
            try
            {
                // Se la connessione è aperta
                if (_connessione?.State != ConnectionState.Closed)
                {
                    // Chiude la connessione con il database
                    _connessione?.Close();
                }
            }
            // Se si verifica un'eccezione SQL
            catch (SqlException eccezione)
            {
                // Solleva un'eccezione con il relativo messaggio di errore
                throw new ErroreProcedura("errore durante la disconnessione dal database", eccezione);
            }
            // Se si verifica un'eccezione generica
            catch (Exception eccezione)
            {
                // Solleva un'eccezione con il relativo messaggio di errore
                throw new ErroreProcedura("errore durante la disconnessione dal database", eccezione);
            }
        } // Disconnette

        /// <summary>
        /// Rilascia le risorse utilizzate dalla classe Database.
        /// </summary>
        public void Dispose()
        {
            // Rilascia le risorse della connessione al database.
            _connessione?.Dispose();

            // Annulla il riferimento alla connessione.
            _connessione = null;
        } // Dispose

        /// <summary>
        /// Verifica lo stato della connessione al database.
        /// </summary>
        /// <returns><see langword="true"/> se la connessione è aperta. In caso contrario, <see langword="false"/>.</returns>
        public bool VerificaConnessione()
        {
            // Prova a verificare la connessione al database.
            try
            {
                // Restituisce lo stato della connessione
                return _connessione != null && _connessione.State == ConnectionState.Open;
            }
            // Se viene sollevata un eccezione
            catch
            {
                // Restituisce un esito negativo.
                return false;
            }
        }

        /// <summary>
        /// Verifica se le tabelle previste sono presenti nel database.
        /// </summary>
        /// <param name="errore">Messaggio di errore in caso di tabelle non presenti.</param>
        /// <returns><see langword="true"/> se le tabelle sono presenti. In caso contrario, <see langword="false"/>.</returns>
        private bool VerificaPresenzaTabelle(out string errore)
        {
            // Prova a verificare la presenza delle tabelle.
            try
            {
                const string sql = @"
                    SELECT COUNT(*)
                    FROM INFORMATION_SCHEMA.TABLES
                    WHERE TABLE_SCHEMA = @schema
                    AND TABLE_NAME IN ('UTENTI', 'UTENTI_AGGIORNAMENTI');";

                using (SqlCommand comando = new SqlCommand(sql, _connessione))
                {
                    comando.Parameters.AddWithValue("@schema", Configurazione.SchemaTari);
                    bool presenti = Convert.ToInt32(comando.ExecuteScalar()) == 2;
                    errore = presenti ? null : "tabelle Tari assenti";
                    return presenti;
                }
            }
            // Se viene sollevata un eccezione
            catch
            {
                // Assegna il messaggio di errore "tabelle non presenti".
                errore = "tabelle non presenti";

                // Restituisce un esito negativo.
                return false;
            }
        }

        /// <summary>
        /// Verifica se gli schema previsti sono presenti nel database.
        /// </summary>
        /// <param name="errore">Messaggio di errore in caso di schema non presenti.</param>
        /// <returns><see langword="true"/> se gli schema sono presenti. In caso contrario, <see langword="false"/>.</returns>
        private bool VerificaSchema(out string errore)
        {
            // Query SQL verificare la presenza dello schema
            string sql = "SELECT COUNT(*) FROM sys.schemas WHERE name = @schemaTari";
            //string sql = "SELECT COUNT(schema_name) FROM INFORMATION_SCHEMA.SCHEMATA WHERE schema_name IN (@schemaTari, @schemaStradario)";

            // Prova a verificare la presenza degli schema
            try
            {
                // Istanzia il comando SQL
                using (SqlCommand command = new(sql, this._connessione))
                {
                    // Aggiunge i parametri alla query
                    command.Parameters.AddWithValue("@schemaTari", Configurazione.SchemaTari);
                    //command.Parameters.AddWithValue("@schemaStradario", Configurazione.SchemaStradario);

                    // Esegue la query.
                    using (SqlDataReader lettore = command.ExecuteReader())
                    {
                        // Legge il risultato della query.
                        lettore.Read();

                        // Assegna come messaggio di errore una stringa nulla.
                        errore = null;

                        // Restituisce un esito positivo se il risultato è uguale a 2, altrimenti negativo.
                        //return lettore.GetInt32(0) == 2;

                        // Restituisce un esito positivo se il risultato è uguale a 1, altrimenti negativo.
                        return lettore.GetInt32(0) == 1;

                    }
                }
            }
            // Se viene sollevata un eccezione
            catch
            {
                // Assegna il messaggio di errore "schema non presenti".
                errore = "schema non presenti";

                // Restituisce un esito negativo.
                return false;
            }
        }

        /*
        /// <summary>
        /// Verifica se la tabella ha la struttura prevista.
        /// </summary>
        /// <param name="errore">Messaggio di errore in caso di tabella con struttura diversa da quella prevista.</param>
        /// <returns><see langword="true"/> se la tabella ha la struttura prevista. In caso contrario, <see langword="false"/>.</returns>
        private bool VerificaStrutturaTabella(out string errore)
        {
            //
            errore = null;
            return true;
            //

            // Dichiarazione delle variabili locali
            byte[] arrayHash = null;   // array di byte per l'hash
            string stringaHash = null; // stringa per l'hash

            // Query SQL per verificare i campi delle tabelle Tari
            string sql = @$"
                SELECT HASHBYTES('MD5', CONVERT(VARBINARY(MAX), (
                    SELECT COLUMN_NAME AS NOME, DATA_TYPE AS TIPO,
                        CASE
                            WHEN DATA_TYPE IN('char', 'varchar', 'nchar', 'nvarchar', 'text') THEN CAST(CHARACTER_MAXIMUM_LENGTH AS VARCHAR)
                            WHEN DATA_TYPE IN('decimal', 'numeric', 'float', 'real', 'int', 'bigint', 'smallint', 'tinyint') THEN CAST(NUMERIC_PRECISION AS VARCHAR)
                            ELSE NULL
                        END AS LUNGHEZZA
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_SCHEMA = @schema AND
                          TABLE_NAME = @tabella
                    ORDER BY COLUMN_NAME
                    FOR XML PATH(''), TYPE
                )))";

            // Prova a verificare i campi della tabella
            try
            {
                // Istanzia il comando SQL
                using (SqlCommand command = new(sql, _connessione))
                {
                    // Aggiunge il parametro "schema" alla query
                    command.Parameters.AddWithValue("@schema", Configurazione.SchemaDatabase);

                    // Aggiunge i parametri "tabella" alla query
                    command.Parameters.AddWithValue("@tabella", Configurazione.TabellaDatabase);

                    // Esecuzione della query e lettura dell'hash
                    arrayHash = (byte[])command.ExecuteScalar();

                    // Verifica se l'hash è stato calcolato
                    if (arrayHash != null)
                    {
                        // Converte l'array di byte in stringa
                        stringaHash = BitConverter.ToString(arrayHash).Replace("-", "").ToLower();

                        // Libera la memoria assegnata all'array
                        arrayHash = null;
                    }

                    // Verifica se l'hash è uguale a quello previsto
                    if (stringaHash == Configurazione.Hash)
                    {
                        // Assegna come messaggio di errore una stringa nulla
                        errore = null;

                        // Restituisce true
                        return true;
                    }
                    else
                    {
                        // Assegna il messaggio di errore "tabella non valida"
                        errore = "tabella valida";

                        // Restituisce false
                        return false;
                    }
                }
            }
            // Se viene sollevata un eccezione
            catch
            {
                // Assegna il messaggio di errore "tabella non valida"
                errore = "tabella non valida";

                // Restituisce false
                return false;
            }
        }
        */
    }
}
