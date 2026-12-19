using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ServiceCenter;

// The supplied VisioBible edition contains a few broken verse markers. Match
// the exact book contents so the corrections cannot affect other editions.
internal static class Turkoniak2022
{
    internal static int Identify(string shortName, byte[] contents)
    {
        if (!shortName.Equals("UAT", StringComparison.OrdinalIgnoreCase)) return 0;

        return Convert.ToHexString(SHA256.HashData(contents)) switch
        {
            "362FB52D645AED87004F62B4F2F7F135D05787B0A2793A6FBC2D4411E6F7C2F6" => 3,
            "FACEE1116A3445321B66A1F544247BB9FC363D7C7889CD0E0B9452BDE0820970" => 11,
            "6278D2980E6D4DB274ACF411E35A27303C87BF0D44B11C8876C97508FFE406FE" => 23,
            "76B765C26FA93338731CAD0787205E9E82EAEE7F3A166A8997C3215BF32F7354" => 51,
            _ => 0
        };
    }

    // Paragraph indexes are zero-based within the chapter.
    internal static string? Correct(int book, int chapter, int paragraph, string block)
    {
        return (book, chapter, paragraph) switch
        {
            (3, 11, 6) => null, // Empty stray marker between verses 6 and 7.
            (11, 18, 0) => null, // Empty marker before the text of verse 1.
            (11, 18, 1) => Renumber(block, 1),
            (23, 119, 24) => null, // Dalet heading preceding verse 25.
            (23, 119, >= 100 and <= 176) => Renumber(block, paragraph),
            (51, 11, 8) => null, // Empty marker before the text of verse 9.
            (51, 11, 9) => Renumber(block, 9),
            _ => block
        };
    }

    private static string Renumber(string block, int verse)
    {
        // In the Psalm, some of the third digits appear after the closing tag.
        var oldNumber = Regex.Match(block, @"^\s*\d+\s*</p>\d?(?=\s|$)", RegexOptions.IgnoreCase);
        if (!oldNumber.Success) throw new InvalidDataException("Не распознана метка стиха в модуле UAT.");
        return $"{verse} {block[oldNumber.Length..]}";
    }
}
