using Diacritics.Extensions;

namespace Coral.Services.Mixes;

/// <summary>Genres of speech, in English, German, French, Spanish and Swedish: Coral offers no tracklist for these.</summary>
public static class SpokenWord
{
    /// <summary>A genre with one of these anywhere in it, for example "Hörbuch (Krimi)".</summary>
    private static readonly string[] Anywhere =
    [
        "audiobook", "podcast", "spokenword", "audiodrama", "radiodrama", "radioplay", // English
        "horbuch", "hoerbuch", "horspiel", "hoerspiel", // German
        "livreaudio", "livresaudio", "audiolivre", "radiophonique", // French
        "audiolibro", "radioteatro", "radionovela", "palabrahablada", // Spanish
        "ljudbok", "ljudbocker", "talbok", "talbocker", "radioteater", "poddradio", // Swedish
    ];

    /// <summary>A genre that is one of these: too short, or too common in names of music, to look for inside one.</summary>
    private static readonly HashSet<string> Whole =
    [
        "speech", "speeches", "spoken", "booksspoken", "comedy", "standup", "standupcomedy", "lecture", "lectures", "interview", "interviews",
        "sermon", "storytelling", "talk", "talkradio",
        "horbucher", "hoerbuecher", "lesung", "lesungen", "vortrag", "vortrage", "rede", "reden", "kabarett", "marchen", "maerchen", "gesprochenes", "gesprocheneswort",
        "balado", "conference", "conferences", "discours", "conte", "contes", "humour", "entretien", "entretiens",
        "conferencia", "conferencias", "discurso", "discursos", "cuento", "cuentos", "comedia", "humor", "monologo", "monologos", "entrevista", "entrevistas", "charla", "charlas",
        "tal", "talat", "foredrag", "forelasning", "forelasningar", "sagor", "podd", "poddar", "intervju", "intervjuer", "komedi", "standupkomik", "staupp",
    ];

    public static bool Is(string genre)
    {
        var name = new string(genre.ToLowerInvariant().RemoveDiacritics().Where(char.IsLetter).ToArray());
        return Whole.Contains(name) || Anywhere.Any(name.Contains);
    }
}
