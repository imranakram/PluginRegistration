using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Text;
using Xrm.Sdk.PluginRegistration.Helpers;
using Xrm.Sdk.PluginRegistration.Models;

namespace Xrm.Sdk.PluginRegistration.Tests.Export
{
    /// <summary>
    /// The CSV export is UTF-8 with a byte order mark (#198). It used the Windows code page, which
    /// turned every character outside it into '?'.
    /// </summary>
    [TestFixture]
    public class CsvExportTests
    {
        // Nordic, Polish, Cyrillic, Japanese and a character outside the Basic Multilingual Plane:
        // no single Windows code page holds them all
        private const string Description = "Kåre Łukasz Жанна 日本 \U0001F600, \"quoted\"";

        private string _path;

        [SetUp]
        public void CreatePath() => _path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".csv");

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

        private void Export(params ExportModel[] records)
        {
            using (var csv = CsvExport.CreateWriter(_path))
            {
                csv.WriteRecords(records);
            }
        }
    }
}
