using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.MovieBoxPro.Api;

/// <summary>
/// Top level MovieBoxPro API response.
/// </summary>
public sealed class MbpResponse
{
    /// <summary>Gets or sets the result code (1 = success).</summary>
    [JsonPropertyName("code")]
    public int Code { get; set; }

    /// <summary>Gets or sets the result message.</summary>
    [JsonPropertyName("msg")]
    public string? Msg { get; set; }

    /// <summary>Gets or sets the response data.</summary>
    [JsonPropertyName("data")]
    public JsonElement Data { get; set; }
}

/// <summary>
/// A movie, series or episode entry from a MovieBoxPro list or detail response.
/// </summary>
public sealed class MbpItem
{
    /// <summary>Gets or sets the MovieBoxPro id.</summary>
    [JsonPropertyName("id")]
    public JsonElement Id { get; set; }

    /// <summary>Gets or sets the title.</summary>
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    /// <summary>Gets or sets the name (movie lists use name).</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the poster URL.</summary>
    [JsonPropertyName("poster")]
    public string? Poster { get; set; }

    /// <summary>Gets or sets the small poster URL.</summary>
    [JsonPropertyName("poster_min")]
    public string? PosterMin { get; set; }

    /// <summary>Gets or sets the original poster URL.</summary>
    [JsonPropertyName("poster_org")]
    public string? PosterOrg { get; set; }

    /// <summary>Gets or sets the box type (1 = movie, 2 = TV show).</summary>
    [JsonPropertyName("box_type")]
    public JsonElement BoxType { get; set; }

    /// <summary>Gets or sets the release year.</summary>
    [JsonPropertyName("year")]
    public JsonElement Year { get; set; }

    /// <summary>Gets or sets the IMDb id (movie lists use imdb).</summary>
    [JsonPropertyName("imdb")]
    public string? Imdb { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    [JsonPropertyName("imdb_id")]
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the IMDb rating.</summary>
    [JsonPropertyName("imdb_rating")]
    public JsonElement ImdbRating { get; set; }

    /// <summary>Gets or sets the runtime in minutes.</summary>
    [JsonPropertyName("runtime")]
    public JsonElement Runtime { get; set; }

    /// <summary>Gets or sets the comma separated genres.</summary>
    [JsonPropertyName("cats")]
    public string? Cats { get; set; }

    /// <summary>Gets or sets the plot description.</summary>
    [JsonPropertyName("description")]
    public string? Description { get; set; }

    /// <summary>Gets or sets the backdrop image URL.</summary>
    [JsonPropertyName("banner_mini")]
    public string? BannerMini { get; set; }

    /// <summary>Gets or sets the backdrop image URL.</summary>
    [JsonPropertyName("banner")]
    public string? Banner { get; set; }

    /// <summary>Gets or sets the age rating.</summary>
    [JsonPropertyName("content_rating")]
    public string? ContentRating { get; set; }

    /// <summary>Gets or sets the TMDb id.</summary>
    [JsonPropertyName("tmdb_id")]
    public JsonElement TmdbId { get; set; }

    /// <summary>Gets or sets the release date text.</summary>
    [JsonPropertyName("released")]
    public string? Released { get; set; }

    /// <summary>Gets or sets the quality tag.</summary>
    [JsonPropertyName("quality_tag_new")]
    public string? QualityTagNew { get; set; }

    /// <summary>Gets or sets the season list of a TV detail response.</summary>
    [JsonPropertyName("season")]
    public JsonElement Season { get; set; }

    /// <summary>Gets or sets the latest season number of a TV detail response.</summary>
    [JsonPropertyName("max_season")]
    public JsonElement MaxSeason { get; set; }

    /// <summary>Gets or sets the episodes of a TV detail response.</summary>
    [JsonPropertyName("episode")]
    public List<MbpEpisode>? Episodes { get; set; }
}

/// <summary>
/// An episode entry from a MovieBoxPro response.
/// </summary>
public sealed class MbpEpisode
{
    /// <summary>Gets or sets the TV show id.</summary>
    [JsonPropertyName("tid")]
    public JsonElement Tid { get; set; }

    /// <summary>Gets or sets the episode title.</summary>
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    /// <summary>Gets or sets the season number.</summary>
    [JsonPropertyName("season")]
    public JsonElement Season { get; set; }

    /// <summary>Gets or sets the episode number.</summary>
    [JsonPropertyName("episode")]
    public JsonElement Episode { get; set; }

    /// <summary>Gets or sets the runtime in minutes.</summary>
    [JsonPropertyName("runtime")]
    public JsonElement Runtime { get; set; }

    /// <summary>Gets or sets the thumbnail URL.</summary>
    [JsonPropertyName("thumbs")]
    public string? Thumbs { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    [JsonPropertyName("imdb_id")]
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the description.</summary>
    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

/// <summary>
/// A section of the MovieBoxPro home feed.
/// </summary>
public sealed class MbpSection
{
    /// <summary>Gets or sets the section type.</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>Gets or sets the section name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the box type.</summary>
    [JsonPropertyName("box_type")]
    public JsonElement BoxType { get; set; }

    /// <summary>Gets or sets the items of the section.</summary>
    [JsonPropertyName("list")]
    public List<MbpItem>? List { get; set; }
}

/// <summary>
/// The data object of a MovieBoxPro download URL response.
/// </summary>
public sealed class MbpDownloadData
{
    /// <summary>Gets or sets the source entries.</summary>
    [JsonPropertyName("list")]
    public List<MbpDownloadSource>? List { get; set; }
}

/// <summary>
/// One playable source entry of a MovieBoxPro download URL response.
/// </summary>
public sealed class MbpDownloadSource
{
    /// <summary>Gets or sets the original file entry.</summary>
    [JsonPropertyName("org_file")]
    public MbpStream? OrgFile { get; set; }

    /// <summary>Gets or sets the direct quality entries.</summary>
    [JsonPropertyName("quality_list")]
    public List<MbpStream>? QualityList { get; set; }

    /// <summary>Gets or sets the HLS quality entries.</summary>
    [JsonPropertyName("hls_quality_list")]
    public List<MbpStream>? HlsQualityList { get; set; }
}

/// <summary>
/// One stream option with its URL.
/// </summary>
public sealed class MbpStream
{
    /// <summary>Gets or sets the quality name.</summary>
    [JsonPropertyName("quality")]
    public string? Quality { get; set; }

    /// <summary>Gets or sets the stream URL.</summary>
    [JsonPropertyName("path")]
    public string? Path { get; set; }

    /// <summary>Gets or sets the HLS playlist URL.</summary>
    [JsonPropertyName("m3u8_url")]
    public string? M3u8Url { get; set; }

    /// <summary>Gets or sets the stream format.</summary>
    [JsonPropertyName("format")]
    public string? Format { get; set; }

    /// <summary>Gets or sets the file name.</summary>
    [JsonPropertyName("filename")]
    public string? Filename { get; set; }

    /// <summary>Gets or sets the entry type (audio entries are skipped).</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }
}

/// <summary>
/// The MovieBoxPro user returned by the login check.
/// </summary>
public sealed class MbpLoginUser
{
    /// <summary>Gets or sets the session token (uid_v2).</summary>
    public string UidV2 { get; set; } = string.Empty;

    /// <summary>Gets or sets the numeric user id.</summary>
    public string Uid { get; set; } = string.Empty;

    /// <summary>Gets or sets the user name.</summary>
    public string Username { get; set; } = string.Empty;
}

/// <summary>
/// Result of a MovieBoxPro login check.
/// </summary>
/// <param name="Success">True when the login is approved and a token was returned.</param>
/// <param name="Message">Status message.</param>
/// <param name="User">The logged in user when successful.</param>
public sealed record LoginCheckResult(bool Success, string Message, MbpLoginUser? User);

/// <summary>
/// Reads a JSON text field that MovieBoxPro sometimes sends as a number, a boolean or an array.
/// </summary>
public sealed class LenientStringConverter : JsonConverter<string>
{
    /// <inheritdoc />
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                if (reader.TryGetInt64(out var whole))
                {
                    return whole.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return reader.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
            case JsonTokenType.True:
                return "true";
            case JsonTokenType.False:
                return "false";
            case JsonTokenType.Null:
                return null;
            default:
                reader.Skip();
                return null;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value);
    }
}

/// <summary>
/// Helpers to read loosely typed values from MovieBoxPro JSON.
/// </summary>
public static class JsonHelpers
{
    /// <summary>
    /// Gets serializer options used for MovieBoxPro payloads.
    /// </summary>
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            NumberHandling = JsonNumberHandling.AllowReadingFromString
        };
        options.Converters.Add(new LenientStringConverter());
        return options;
    }

    /// <summary>
    /// Reads a JSON element as a string, accepting numbers and booleans.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The string value, or an empty string.</returns>
    public static string Str(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() ?? string.Empty,
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    /// <summary>
    /// Reads a JSON element as an integer.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The integer value, or 0.</returns>
    public static int Int(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value))
        {
            return value;
        }

        if (element.ValueKind == JsonValueKind.String && int.TryParse(element.GetString(), out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    /// <summary>
    /// Reads a JSON element as a long integer.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The long value, or 0.</returns>
    public static long Long(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value))
        {
            return value;
        }

        if (element.ValueKind == JsonValueKind.String && long.TryParse(element.GetString(), out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    /// <summary>
    /// Reads a JSON element as a double.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The double value, or 0.</returns>
    public static double Double(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value))
        {
            return value;
        }

        if (element.ValueKind == JsonValueKind.String
            && double.TryParse(element.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    /// <summary>
    /// Deserializes a JSON array element to a list.
    /// </summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="element">The element.</param>
    /// <returns>The list, or an empty list when the element is not an array.</returns>
    public static List<T> AsList<T>(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<T>>(element.GetRawText(), Options) ?? [];
    }

    /// <summary>
    /// Deserializes a JSON object element.
    /// </summary>
    /// <typeparam name="T">The target type.</typeparam>
    /// <param name="element">The element.</param>
    /// <returns>The object, or null when the element is not an object.</returns>
    public static T? AsObject<T>(JsonElement element)
        where T : class
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return JsonSerializer.Deserialize<T>(element.GetRawText(), Options);
    }
}
