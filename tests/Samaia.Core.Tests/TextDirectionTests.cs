using Samaia.Core.Library;

public class TextDirectionTests
{
    [Theory]
    [InlineData("Alexander rybak - fairy tale", false)]
    [InlineData("سورة الفاتحة", true)]
    [InlineData("2021 - سورة", true)]      // digits and punctuation are skipped
    [InlineData("(Live) عمرو دياب", false)]
    [InlineData("ﻻ", true)]                 // presentation form
    public void First_strong_letter_decides(string text, bool rtl) => Assert.Equal(rtl, TextDirection.IsRightToLeft(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1234 - !")]
    public void No_letters_inherit(string? text) => Assert.Null(TextDirection.IsRightToLeft(text));
}
