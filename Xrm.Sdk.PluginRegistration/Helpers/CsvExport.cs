namespace Xrm.Sdk.PluginRegistration.Helpers
{
    using CsvHelper;
    using Models;
    using System.Globalization;
    using System.IO;
    using System.Text;

    /// <summary>
    /// Writes the CSV export (#198).
    /// </summary>
    public static class CsvExport
    {
        /// <summary>
        /// UTF-8 with a byte order mark. UTF-8 stores every character, and the mark tells Excel the
        /// file is UTF-8. The export used Encoding.Default, the Windows code page, which turned any
        /// character outside it into '?'.
        /// </summary>
        public static readonly Encoding FileEncoding = new UTF8Encoding(true);

        /// <summary>
        /// Creates or overwrites the file and writes the header row.
        /// </summary>
        public static CsvWriter CreateWriter(string filePath)
        {
            var writer = new StreamWriter(filePath, false, FileEncoding);
            var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);

            csv.WriteHeader<ExportModel>();
            csv.NextRecord();
            return csv;
        }
    }
}
