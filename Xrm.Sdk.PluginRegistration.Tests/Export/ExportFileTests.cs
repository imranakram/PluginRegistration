using NUnit.Framework;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xrm.Sdk.PluginRegistration.Helpers;
using Xrm.Sdk.PluginRegistration.Models;

namespace Xrm.Sdk.PluginRegistration.Tests.Export
{
    /// <summary>
    /// The CSV export is UTF-8 with a byte order mark (#198). It used the Windows code page, which
    /// turned every character outside it into '?'. An Excel export replaces a file that is already there.
    /// </summary>
    [TestFixture]
    public class ExportFileTests
    {
        // Nordic, Polish, Cyrillic, Japanese and a character outside the Basic Multilingual Plane:
        // no single Windows code page holds them all
        private const string Description = "Kåre Łukasz Жанна 日本 \U0001F600, \"quoted\"";

        private string _path;

        [SetUp]
        public void CreatePath() => _path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        [TearDown]
        public void DeleteFile() => File.Delete(_path);

        [Test]
        public void TheFileStartsWithTheUtf8ByteOrderMark()
        {
            Export(new ExportModel { AssemblyName = "Contoso.Plugins" });

            var bytes = File.ReadAllBytes(_path);
            Assert.That(bytes.Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
        }

        [Test]
        public void EveryCharacterSurvives()
        {
            Export(new ExportModel { AssemblyName = "Contoso.Plugins", Description = Description });

            var text = File.ReadAllText(_path, Encoding.UTF8);
            Assert.That(text, Does.Contain("\"Kåre Łukasz Жанна 日本 \U0001F600, \"\"quoted\"\"\""));
            Assert.That(text, Does.Not.Contain("?"));
        }

        [Test]
        public void TheHeaderIsWrittenOnce()
        {
            Export(new ExportModel { AssemblyName = "A" }, new ExportModel { AssemblyName = "B" });

            var lines = File.ReadAllLines(_path, Encoding.UTF8);
            Assert.That(lines.Length, Is.EqualTo(3));
            Assert.That(lines[0], Does.StartWith("Assembly,"));
            Assert.That(lines.Count(l => l.StartsWith("Assembly,")), Is.EqualTo(1));
        }

        [Test]
        public void AnExistingFileIsReplaced()
        {
            File.WriteAllText(_path, new string('x', 10000));

            Export(new ExportModel { AssemblyName = "Contoso.Plugins" });

            var lines = File.ReadAllLines(_path, Encoding.UTF8);
            Assert.That(lines.Length, Is.EqualTo(2));
            Assert.That(lines[1], Does.StartWith("Contoso.Plugins,"));
        }

        [Test]
        public void AnExcelExportHasOneSheetWithTheRecords()
        {
            ExportFile.WriteExcel(_path, "Contoso", new[] { new ExportModel { AssemblyName = "First.Plugins" } });

            Assert.That(SheetNames(), Is.EqualTo(new[] { "Contoso" }));
            Assert.That(ExcelText(), Does.Contain("First.Plugins"));
        }

        [Test]
        public void AnExcelExportReplacesAnEarlierExportOfTheSameOrganization()
        {
            ExportFile.WriteExcel(_path, "Contoso", new[] { new ExportModel { AssemblyName = "First.Plugins" } });
            ExportFile.WriteExcel(_path, "Contoso", new[] { new ExportModel { AssemblyName = "Second.Plugins" } });

            Assert.That(SheetNames(), Is.EqualTo(new[] { "Contoso" }));
            Assert.That(ExcelText(), Does.Contain("Second.Plugins").And.Not.Contain("First.Plugins"));
        }

        [Test]
        public void AnExcelExportReplacesAnExportOfAnotherOrganization()
        {
            ExportFile.WriteExcel(_path, "Contoso", new[] { new ExportModel { AssemblyName = "First.Plugins" } });
            ExportFile.WriteExcel(_path, "Fabrikam", new[] { new ExportModel { AssemblyName = "Second.Plugins" } });

            Assert.That(SheetNames(), Is.EqualTo(new[] { "Fabrikam" }));
            Assert.That(ExcelText(), Does.Contain("Second.Plugins").And.Not.Contain("First.Plugins"));
        }

        /// <summary>
        /// The names in xl/workbook.xml, read without EPPlus so the test doesn't depend on how it opens files.
        /// </summary>
        private IEnumerable<string> SheetNames()
        {
            var workbook = ReadEntries().Single(e => e.Key == "xl/workbook.xml").Value;
            return Regex.Matches(workbook, "<sheet [^>]*name=\"([^\"]*)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
        }

        private string ExcelText() => string.Concat(ReadEntries().Where(e => e.Key.StartsWith("xl/")).Select(e => e.Value));

        private Dictionary<string, string> ReadEntries()
        {
            using (var stream = File.OpenRead(_path))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                return zip.Entries.Where(e => e.FullName.EndsWith(".xml")).ToDictionary(e => e.FullName, e =>
                {
                    using (var reader = new StreamReader(e.Open()))
                    {
                        return reader.ReadToEnd();
                    }
                });
            }
        }

        private void Export(params ExportModel[] records)
        {
            using (var csv = ExportFile.CreateCsvWriter(_path))
            {
                csv.WriteRecords(records);
            }
        }
    }
}
