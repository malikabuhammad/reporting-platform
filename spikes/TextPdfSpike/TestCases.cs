namespace TextPdfSpike;

public sealed record TestCase(string Id, string Title, string Text, bool Rtl, double? WrapWidth = null);

public static class TestCases
{
    public const string MixedBidi = "Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD";

    public static readonly TestCase[] All =
    [
        new("A", "Arabic", "مرحبا بكم في منصة التقارير", Rtl: true),
        new("B1", "Arabic + numbers (line 1)", "رقم الفاتورة: INV-2026-00125", Rtl: true),
        new("B2", "Arabic + numbers (line 2)", "الإجمالي: 1,250.75 د.أ", Rtl: true),
        new("C-rtl", "Mixed BiDi, RTL paragraph", MixedBidi, Rtl: true),
        new("C-ltr", "Mixed BiDi, LTR paragraph", MixedBidi, Rtl: false),
        new("D", "Punctuation", "(2026/09/19) أحمد - Invoice #125: 150.00 JOD", Rtl: true),
        new("E", "Multiline (wrapped at 260pt)",
            "تتيح منصة التقارير إنشاء الفواتير والتقارير المالية باللغة العربية مع دعم كامل للاتجاه من اليمين إلى اليسار، " +
            "وتعرض أرقام الفواتير مثل INV-2026-00125 والمبالغ مثل 1,250.75 بشكل صحيح داخل النص العربي، " +
            "كما تدعم تقسيم النص الطويل إلى عدة أسطر دون كسر الكلمات.",
            Rtl: true, WrapWidth: 260),
        new("F", "Latin", "The quick brown fox jumps over the lazy dog.", Rtl: false),
    ];
}
