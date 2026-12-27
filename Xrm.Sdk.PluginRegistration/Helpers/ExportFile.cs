namespace Xrm.Sdk.PluginRegistration.Helpers
{
    using CsvHelper;
    using Models;
    using OfficeOpenXml;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    /// <summary>
    /// Writes the export to a CSV or Excel file.
    /// </summary>
    public static class ExportFile
    {
        private const string EpplusLicenseOrganization = "Plugin Registration Tool in XrmToolBox";

        /// <summary>
        /// UTF-8 with a byte order mark (#198). UTF-8 stores every character, and the mark tells Excel the
        /// file is UTF-8. The export used Encoding.Default, the Windows code page, which turned any
        /// character outside it into '?'.
        /// </summary>
        public static readonly Encoding CsvEncoding = new UTF8Encoding(true);

        /// <summary>
        /// Creates or overwrites the file and writes the header row.
        /// </summary>
        public static CsvWriter CreateCsvWriter(string filePath)
        {
            var writer = new StreamWriter(filePath, false, CsvEncoding);
            var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);

            csv.WriteHeader<ExportModel>();
            csv.NextRecord();
            return csv;
        }

        /// <summary>
        /// Writes the records to a new workbook with one worksheet, and creates or overwrites the file.
        /// Opening the file that was already there added a second sheet to it, which failed: with the
        /// same name, or with the records going to its first sheet, onto the earlier export's table.
        /// </summary>
        public static void WriteExcel(string filePath, string sheetName, IEnumerable<ExportModel> records)
        {
            ExcelPackage.License.SetNonCommercialOrganization(EpplusLicenseOrganization);

            using (var xlPackage = new ExcelPackage())
            {
                var worksheet = xlPackage.Workbook.Worksheets.Add(sheetName);

                worksheet.Cells.LoadFromCollection(records, true, OfficeOpenXml.Table.TableStyles.Light8);
                xlPackage.SaveAs(new FileInfo(filePath));
            }
        }
    }
}
