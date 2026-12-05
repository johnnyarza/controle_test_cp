using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ProbetaControl.Models;

namespace ProbetaControl.Services.Reports
{
    /// <summary>What the ensayo report prints: the test, its design and the chosen probetas.</summary>
    public sealed class TestReportData
    {
        public CompressionTest Test { get; set; }

        /// <summary>With its materials; null if it could not be read.</summary>
        public ConcreteDesign Design { get; set; }

        /// <summary>Printed in this order (archived ones are left out by the caller).</summary>
        public IReadOnlyList<Specimen> Specimens { get; set; }

        public ReportBranding Branding { get; set; }

        public DateTime PrintedOn { get; set; }
    }

    /// <summary>
    /// The optional parts of the ensayo report ("Incluir en el informe" in the preview window); all on by default.
    /// The test data and the probetas table are always printed.
    /// </summary>
    public sealed class TestReportSections
    {
        /// <summary>"Dosificación por m³": the materials table next to the test data (fck, slump and a/c stay).</summary>
        public bool Mix { get; set; } = true;

        /// <summary>"Resumen por edad": minimum, average and % fck per age.</summary>
        public bool Summary { get; set; } = true;

        /// <summary>"Gráfico": the strength of each probeta by age, with the fck line.</summary>
        public bool Chart { get; set; } = true;

        public static TestReportSections All => new TestReportSections();
    }

    /// <summary>
    /// "Rotura a compresión simple de probetas cilíndricas de hormigón" (landscape): test data and mix design,
    /// the probetas table, a summary by age with the strength chart, then the note and the stamp. The mix, the
    /// summary and the chart can be left out (<see cref="TestReportSections"/>).
    /// </summary>
    public static class TestReport
    {
        public const string Title = "Rotura a compresión simple de probetas cilíndricas de hormigón";

        /// <param name="sections">What to include; null = everything.</param>
        public static Document Build(TestReportData data, TestReportSections sections = null)
        {
            sections = sections ?? TestReportSections.All;
            var test = data.Test;
            var layout = ReportLayout.Create(Title, data.Branding, landscape: true, data.PrintedOn, new[]
            {
                string.Format(CultureInfo.InvariantCulture, "Ensayo Nº {0}", test.Id),
                "Fecha: " + AppCulture.FormatDate(test.TestDate),
            });

            AddTestData(layout, data, sections.Mix);
            AddResults(layout, data);
            AddSummary(layout, data, sections);
            layout.AddNoteAndStamp(data.Branding);
            return layout.Document;
        }

        /// <summary>
        /// Client, provider, project and design on the left; the mix (materials and kg/m³) on the right. Without the
        /// mix, the fields take the whole width in two columns.
        /// </summary>
        private static void AddTestData(ReportLayout layout, TestReportData data, bool withMix)
        {
            var test = data.Test;
            var design = data.Design;
            var fields = new List<(string Label, string Value)>
            {
                ("Cliente", test.ClientName),
                ("Proveedor del hormigón", test.ConcreteProviderName),
                ("Proyecto / obra", test.ProjectName),
                ("Ubicación", test.Address),
                ("Dosificación", test.ConcreteDesignDescription),
                ("Resistencia de diseño (fck)", string.Format(AppCulture.Display, "{0:#,##0.##} kg/cm²", test.ConcreteDesignFck)),
                ("Slump de diseño", SlumpText(design?.Slump)),
            };
            var ratio = design?.WaterCementRatio;
            if (ratio.HasValue)
            {
                fields.Add(("Relación agua/cemento", AppCulture.Number(ratio.Value, 2)));
            }

            const double GapMm = 6;
            const double LabelMm = 40;
            var outer = layout.Section.AddTable();
            outer.LeftPadding = outer.RightPadding = 0;
            if (!withMix)
            {
                var half = (layout.ContentWidthMm - GapMm) / 2;
                outer.AddColumn(Unit.FromMillimeter(half));
                outer.AddColumn(Unit.FromMillimeter(GapMm));
                outer.AddColumn(Unit.FromMillimeter(half));
                var columns = outer.AddRow();
                var leftCount = (fields.Count + 1) / 2;
                AddFields(columns.Cells[0], fields.Take(leftCount), LabelMm, half - LabelMm);
                AddFields(columns.Cells[2], fields.Skip(leftCount), LabelMm, half - LabelMm);
                return;
            }

            var mixWidth = Math.Min(118, layout.ContentWidthMm * 0.45);
            var dataWidth = layout.ContentWidthMm - mixWidth - GapMm;
            outer.AddColumn(Unit.FromMillimeter(dataWidth));
            outer.AddColumn(Unit.FromMillimeter(GapMm));
            outer.AddColumn(Unit.FromMillimeter(mixWidth));
            var row = outer.AddRow();
            AddFields(row.Cells[0], fields, LabelMm, dataWidth - LabelMm);

            var mixCell = row.Cells[2];
            var materials = design?.UsedMaterials ?? Array.Empty<ConcreteDesignMaterial>();
            var caption = mixCell.AddParagraph("Dosificación por m³ de hormigón");
            caption.Format.Font.Bold = true;
            caption.Format.SpaceAfter = Unit.FromPoint(2);
            if (materials.Count == 0)
            {
                mixCell.AddParagraph("Sin materiales registrados.").Style = "Small";
                return;
            }

            var mix = mixCell.Elements.AddTable();
            mix.Style = "TableText";
            mix.Borders.Color = ReportLayout.Rule;
            mix.Borders.Width = 0.5;
            mix.TopPadding = mix.BottomPadding = Unit.FromPoint(1.2);
            mix.LeftPadding = mix.RightPadding = Unit.FromPoint(3);
            foreach (var width in new[] { 7.0, mixWidth * 0.42, mixWidth * 0.33 })
            {
                mix.AddColumn(Unit.FromMillimeter(width));
            }

            mix.AddColumn(Unit.FromMillimeter(mixWidth - 7 - mixWidth * 0.75)).Format.Alignment = ParagraphAlignment.Right;
            var heading = mix.AddRow();
            heading.Shading.Color = ReportLayout.HeadingFill;
            heading.Format.Font.Bold = true;
            heading.Cells[0].AddParagraph("#");
            heading.Cells[1].AddParagraph("Material");
            heading.Cells[2].AddParagraph("Proveedor");
            heading.Cells[3].AddParagraph("kg/m³");
            var position = 1;
            foreach (var material in materials)
            {
                ReportLayout.AddDataRow(mix,
                    position++.ToString(CultureInfo.InvariantCulture),
                    material.MaterialName,
                    material.ProviderName,
                    ReportLayout.Number(material.QuantityKgPerM3, "0.###"));
            }

            var total = mix.AddRow();
            total.Format.Font.Bold = true;
            total.Cells[0].MergeRight = 2;
            total.Cells[0].AddParagraph("Total");
            total.Cells[3].AddParagraph(AppCulture.Number(design.TotalKgPerM3, 0, 3));
        }

        private static void AddFields(Cell cell, IEnumerable<(string Label, string Value)> fields, double labelMm, double valueMm)
        {
            var table = ReportLayout.AddFieldTable(cell.Elements.AddTable(), labelMm, valueMm);
            foreach (var (label, value) in fields)
            {
                ReportLayout.AddField(table, label, value);
            }
        }

        private static void AddResults(ReportLayout layout, TestReportData data)
        {
            layout.AddHeading(data.Specimens.Count == 1 ? "Resultados (1 probeta)" : $"Resultados ({data.Specimens.Count} probetas)");
            if (data.Specimens.Count == 0)
            {
                layout.Section.AddParagraph("El ensayo no tiene probetas para imprimir.");
                return;
            }

            var table = layout.AddDataTable(new (string, double, bool)[]
            {
                ("Nº", 6, true),
                ("Descripción", 20, false),
                ("Slump (cm)", 7, true),
                ("Moldeo", 10, false),
                ("Rotura", 10, false),
                ("Edad (días)", 7, true),
                ("Ø (cm)", 7, true),
                ("Altura (cm)", 7, true),
                ("Peso (kg)", 7, true),
                ("Densidad (kg/m³)", 9, true),
                ("Carga (t)", 7, true),
                ("Resistencia (kg/cm²)", 10, true),
                ("% fck", 6, true),
            });

            var fck = data.Test.ConcreteDesignFck;
            foreach (var s in data.Specimens)
            {
                var strength = s.StrengthKgPerCm2;
                ReportLayout.AddDataRow(table,
                    s.Id.ToString(CultureInfo.InvariantCulture),
                    s.Code,
                    ReportLayout.Number(s.Slump, "0.#"),
                    AppCulture.FormatDate(s.MoldDate),
                    AppCulture.FormatDate(s.RuptureDate),
                    s.AgeDays.ToString(CultureInfo.InvariantCulture),
                    ReportLayout.Number(s.DiameterCm, "0.00"),
                    ReportLayout.Number(s.HeightCm, "0.00"),
                    ReportLayout.Number(s.WeightKg, "0.000"),
                    ReportLayout.Number(s.DensityKgPerM3, "0"),
                    s.IsTested ? ReportLayout.Number(s.RuptureLoadTon, "0.00") : "—",
                    s.IsTested ? ReportLayout.Number(strength, "0.00") : "—",
                    ReportLayout.Number(SpecimenMath.PercentOfFck(strength, fck), "0"));
            }
        }

        /// <summary>
        /// Averages per age (7, 14, 28 days…) next to the chart, either of them alone ("Resistencia por edad" for
        /// the chart only), or nothing when both are left out.
        /// </summary>
        private static void AddSummary(ReportLayout layout, TestReportData data, TestReportSections sections)
        {
            if (!sections.Summary && !sections.Chart)
            {
                return;
            }

            var tested = data.Specimens.Where(s => s.StrengthKgPerCm2.HasValue).ToList();
            if (tested.Count == 0)
            {
                var what = !sections.Chart ? "el resumen aparece"
                    : !sections.Summary ? "el gráfico aparece"
                    : "el resumen y el gráfico aparecen";
                var pending = layout.Section.AddParagraph($"Todavía no hay probetas rotas: {what} con los primeros resultados.");
                pending.Style = "Small";
                pending.Format.SpaceBefore = Unit.FromMillimeter(2);
                return;
            }

            layout.AddHeading(sections.Summary ? "Resumen por edad" : "Resistencia por edad");
            const double TableMm = 112;
            const double GapMm = 8;
            const double ChartHeightMm = 62;
            var chartMm = Math.Min(140, layout.ContentWidthMm - (sections.Summary ? TableMm + GapMm : 0));

            var outer = layout.Section.AddTable();
            outer.LeftPadding = outer.RightPadding = 0;
            if (sections.Summary)
            {
                outer.AddColumn(Unit.FromMillimeter(TableMm));
            }

            if (sections.Summary && sections.Chart)
            {
                outer.AddColumn(Unit.FromMillimeter(GapMm));
            }

            if (sections.Chart)
            {
                outer.AddColumn(Unit.FromMillimeter(chartMm));
            }

            var row = outer.AddRow();
            var fck = data.Test.ConcreteDesignFck;
            if (sections.Chart)
            {
                var chart = StrengthChart.RenderPng(tested.Select(s => (s.AgeDays, s.StrengthKgPerCm2.Value)).ToList(), fck, chartMm, ChartHeightMm);
                var image = row.Cells[outer.Columns.Count - 1].AddParagraph().AddImage("base64:" + Convert.ToBase64String(chart));
                image.LockAspectRatio = false;
                image.Width = Unit.FromMillimeter(chartMm);
                image.Height = Unit.FromMillimeter(ChartHeightMm);
            }

            if (!sections.Summary)
            {
                return;
            }

            var byAge = row.Cells[0].Elements.AddTable();
            byAge.Style = "TableText";
            byAge.Borders.Color = ReportLayout.Rule;
            byAge.Borders.Width = 0.5;
            byAge.TopPadding = byAge.BottomPadding = Unit.FromPoint(1.5);
            byAge.LeftPadding = byAge.RightPadding = Unit.FromPoint(3);
            foreach (var width in new[] { 18.0, 18, 26, 26, 24 })
            {
                byAge.AddColumn(Unit.FromMillimeter(width)).Format.Alignment = ParagraphAlignment.Right;
            }

            var heading = byAge.AddRow();
            heading.Shading.Color = ReportLayout.HeadingFill;
            heading.Format.Font.Bold = true;
            heading.VerticalAlignment = VerticalAlignment.Bottom;
            heading.Cells[0].AddParagraph("Edad (días)");
            heading.Cells[1].AddParagraph("Probetas");
            heading.Cells[2].AddParagraph("Mínima (kg/cm²)");
            heading.Cells[3].AddParagraph("Media (kg/cm²)");
            heading.Cells[4].AddParagraph("Media % fck");
            foreach (var age in tested.GroupBy(s => s.AgeDays).OrderBy(g => g.Key))
            {
                var strengths = age.Select(s => s.StrengthKgPerCm2.Value).ToList();
                var average = strengths.Average();
                ReportLayout.AddDataRow(byAge,
                    age.Key.ToString(CultureInfo.InvariantCulture),
                    AppCulture.Count(strengths.Count),
                    AppCulture.Number(strengths.Min(), 2),
                    AppCulture.Number(average, 2),
                    ReportLayout.Number(SpecimenMath.PercentOfFck(average, fck), "0"));
            }

            var counts = row.Cells[0].AddParagraph(string.Format(AppCulture.Display,
                "Probetas rotas: {0:#,##0} de {1:#,##0}.", tested.Count, data.Specimens.Count));
            counts.Style = "Small";
            counts.Format.SpaceBefore = Unit.FromPoint(4);
        }

        /// <summary>"8 ± 1 cm" (legacy tolerance rule), "—" without a slump.</summary>
        public static string SlumpText(decimal? slump)
        {
            if (!slump.HasValue || slump.Value <= 0)
            {
                return "—";
            }

            var tolerance = Calculators.SlumpToleranceCm(slump.Value);
            return tolerance.HasValue
                ? string.Format(AppCulture.Display, "{0:#,##0.#} ± {1} cm", slump.Value, tolerance.Value)
                : string.Format(AppCulture.Display, "{0:#,##0.#} cm", slump.Value);
        }
    }
}
