namespace TextPdfSpike;

public sealed record SceneText(PlacedLine Placed, float FontSize, bool IsLabel, string CaseId);

public sealed record SceneBox(float X, float Y, float Width, float Height);

/// <summary>One page worth of positioned, already shaped text. Built ONCE; every backend draws the same scene.
/// This is a miniature of the future pipeline: layout decides everything, backends only draw.</summary>
public sealed record Scene(float PageWidth, float PageHeight, List<SceneText> Texts, List<SceneBox> Boxes)
{
    public const float A4Width = 595.276f, A4Height = 841.89f;
    public const float TextSize = 16f, LabelSize = 8f, Margin = 50f;

    public static Scene Build(HbShaper shaper, IEnumerable<TestCase> cases)
    {
        var scene = new Scene(A4Width, A4Height, [], []);
        var metrics = shaper.GetLineMetrics(TextSize);
        var labelMetrics = shaper.GetLineMetrics(LabelSize);
        var contentWidth = A4Width - 2 * Margin;
        var y = Margin;

        foreach (var testCase in cases)
        {
            var label = LineLayout.Layout(shaper, $"Case {testCase.Id} - {testCase.Title}", rtl: false, LabelSize, null)[0];
            y += labelMetrics.Ascent;
            scene.Texts.Add(new SceneText(new PlacedLine(label, Margin, y), LabelSize, IsLabel: true, testCase.Id));
            y += labelMetrics.Descent + 2;

            var boxWidth = (float)(testCase.WrapWidth ?? contentWidth);
            var boxX = testCase.Rtl ? Margin + contentWidth - boxWidth : Margin;
            var lines = LineLayout.Layout(shaper, testCase.Text, testCase.Rtl, TextSize, testCase.WrapWidth);

            scene.Boxes.Add(new SceneBox(boxX, y, boxWidth, lines.Count * metrics.LineHeight));
            foreach (var line in lines)
            {
                // Alignment "start": right edge for an RTL paragraph, left edge for an LTR paragraph.
                var x = testCase.Rtl ? boxX + boxWidth - line.Width : boxX;
                scene.Texts.Add(new SceneText(new PlacedLine(line, x, y + metrics.Ascent), TextSize, IsLabel: false, testCase.Id));
                y += metrics.LineHeight;
            }

            y += 10;
        }

        return scene;
    }
}
