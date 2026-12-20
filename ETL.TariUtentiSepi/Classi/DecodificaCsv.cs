using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ETL.TariUtentiSepi.Classi
{
    internal static class DecodificaCsv
    {
        // Il proprietario del flusso ne mantiene la responsabilità del rilascio.
        internal static StreamReader Apri(Stream flusso, Encoding codifica, SHA256 sha = null)
        {
            if (flusso == null || !flusso.CanRead || !flusso.CanSeek)
                throw new ErroreProcedura("flusso CSV non leggibile o non posizionabile");

            if (codifica == null || (codifica.CodePage != 1252 && codifica.CodePage != 65001))
                throw new ErroreProcedura("codifica CSV non configurata o non supportata");

            // Verifica il BOM senza permettere a StreamReader di cambiare codifica.
            long posizione = flusso.Position;
            var prefisso = new byte[4];
            int letti = 0;
            while (letti < prefisso.Length)
            {
                int n = flusso.Read(prefisso, letti, prefisso.Length - letti);
                if (n == 0)
                    break;
                letti += n;
            }

            bool bomUtf8 = letti >= 3 && prefisso[0] == 0xEF && prefisso[1] == 0xBB && prefisso[2] == 0xBF;
            // UTF-32 LE condivide il prefisso di UTF-16 LE.
            bool bomNonSupportato =
                (letti >= 2 && ((prefisso[0] == 0xFF && prefisso[1] == 0xFE)
                    || (prefisso[0] == 0xFE && prefisso[1] == 0xFF)))
                || (letti >= 4 && prefisso[0] == 0x00 && prefisso[1] == 0x00
                    && prefisso[2] == 0xFE && prefisso[3] == 0xFF);

            if (bomNonSupportato || (bomUtf8 && codifica.CodePage != 65001))
                throw new ErroreProcedura("BOM del file CSV incompatibile con la codifica configurata");

            if (codifica.CodePage == 65001)
                VerificaFineUtf8(flusso, posizione, codifica);

            // Il solo BOM UTF-8 coerente con la configurazione viene consumato.
            flusso.Position = posizione + (bomUtf8 ? 3 : 0);

            // L'impronta comprende il BOM e gli stessi byte consegnati al decoder, senza riaprire il CSV.
            if (sha != null)
            {
                if (bomUtf8)
                    sha.TransformBlock(prefisso, 0, 3, prefisso, 0);
                flusso = new CryptoStream(flusso, sha, CryptoStreamMode.Read, leaveOpen: true);
            }
            return new StreamReader(flusso, codifica, detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024, leaveOpen: sha == null);
        }

        // StreamReader su .NET Framework può ignorare i byte di un carattere incompleto a EOF.
        // Decodificare esplicitamente l'ultima sequenza, poi il chiamante riposiziona il flusso.
        private static void VerificaFineUtf8(Stream flusso, long inizio, Encoding codifica)
        {
            int quanti = (int)Math.Min(4, flusso.Length - inizio);
            if (quanti <= 0)
                return;

            flusso.Position = flusso.Length - quanti;
            using var lettore = new BinaryReader(flusso, Encoding.ASCII, leaveOpen: true);
            byte[] coda = lettore.ReadBytes(quanti);
            if (coda.Length != quanti)
                throw new ErroreProcedura("CSV incompleto durante il controllo della codifica");

            int primo = quanti - 1;
            while (primo > 0 && (coda[primo] & 0xC0) == 0x80)
                primo--;
            try
            {
                codifica.GetCharCount(coda, primo, quanti - primo);
            }
            catch (DecoderFallbackException)
            {
                throw new ErroreProcedura("sequenza UTF-8 incompleta o non valida alla fine del CSV");
            }
        }
    }
}
