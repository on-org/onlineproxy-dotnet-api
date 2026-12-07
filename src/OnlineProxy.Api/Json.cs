using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlineProxy.Api;

/// <summary>
/// JSON reading shared by the sections. Models keep the server's field names (snake_case on the wire, PascalCase in
/// C#) and its types: money stays a decimal string, dates stay ISO-8601 strings. Server quirks are normalised by the
/// converters below, applied per property.
/// </summary>
internal static class Json
{
    internal static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>Deserialize <paramref name="element"/>; a shape that does not fit becomes <see cref="TransportException"/>.</summary>
    internal static T Read<T>(JsonElement element)
    {
        try
        {
            return element.Deserialize<T>(Options)!;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is FormatException)
        {
            throw Shape(e.Message, element, e);
        }
    }

    /// <summary>The <c>data</c> of an <c>api/v1</c> answer <c>{"data": …}</c>, deserialized.</summary>
    internal static T Data<T>(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("data", out var data)
            ? Read<T>(data)
            : throw Shape("no `data`", element, null);

    private static TransportException Shape(string what, JsonElement element, Exception? inner) =>
        new TransportException($"Unexpected response shape: {what}", null, OnlineProxyClient.Excerpt(element.GetRawText()), inner);
}

/// <summary>
/// A list the server may send as an object with numeric keys (<c>{"0":"RU","2":"BG"}</c>, PHP <c>array_unique</c>):
/// read as its values, in order. Apply with <c>[JsonConverter(typeof(ListishConverter))]</c> on an <see cref="IReadOnlyList{T}"/>.
/// </summary>
internal sealed class ListishConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(IReadOnlyList<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]))!;

    private sealed class Converter<T> : JsonConverter<IReadOnlyList<T>>
    {
        public override IReadOnlyList<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.StartObject)
            {
                return JsonSerializer.Deserialize<Dictionary<string, T>>(ref reader, options)!.Values.ToList();
            }
            return JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? new List<T>();
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ToList(), options);
    }
}

/// <summary>An object the server sends as <c>[]</c> when it is empty (a PHP empty array): <c>[]</c> reads as a new, empty <typeparamref name="T"/>.</summary>
internal sealed class EmptyArrayAsObjectConverter<T> : JsonConverter<T> where T : class, new()
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Skip();
            return new T();
        }
        return JsonSerializer.Deserialize<T>(ref reader, options)!;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
}

/// <summary>
/// Query string builder with the contract's encoding: unset/empty values omitted, booleans <c>1</c>/<c>0</c>, lists with
/// brackets (<c>key[]=a&amp;key[]=b</c>), nested filters as <c>filters[key][]</c>.
/// </summary>
internal sealed class Query
{
    private readonly List<KeyValuePair<string, string>> _pairs = new List<KeyValuePair<string, string>>();

    internal IReadOnlyList<KeyValuePair<string, string>> Pairs => _pairs;

    internal Query Add(string key, string? value)
    {
        if (!string.IsNullOrEmpty(value)) _pairs.Add(new KeyValuePair<string, string>(key, value!));
        return this;
    }

    internal Query Add(string key, long? value) => Add(key, value?.ToString(CultureInfo.InvariantCulture));

    internal Query Add(string key, bool? value) => Add(key, value == null ? null : value.Value ? "1" : "0");

    internal Query Add(string key, IEnumerable<string>? values)
    {
        foreach (var value in values ?? Enumerable.Empty<string>()) Add(key + "[]", value);
        return this;
    }

    /// <summary>The filter's lists as <c>geo_country[]</c> … (or <c>prefix[geo_country][]</c>), then <c>city_rotation</c>.</summary>
    internal Query Filter(FilterWire? filter, string? prefix = null)
    {
        if (filter == null) return this;
        string Key(string k) => prefix == null ? k : $"{prefix}[{k}]";
        foreach (var (key, values) in filter.Lists) Add(Key(key), values);
        return Add(Key("city_rotation"), filter.CityRotation);
    }
}

/// <summary>A filter in wire form: non-empty lists by wire key, in the contract's order, plus <c>city_rotation</c>.</summary>
internal sealed class FilterWire
{
    internal FilterWire(
        IReadOnlyList<string>? geoCountry,
        IReadOnlyList<string>? geoRegion,
        IReadOnlyList<string>? geoCity,
        IReadOnlyList<string>? geoOperator,
        IReadOnlyList<string>? type,
        IReadOnlyList<string>? protocol,
        bool? cityRotation)
    {
        var lists = new List<(string, IReadOnlyList<string>)>();
        void Put(string key, IReadOnlyList<string>? values)
        {
            if (values != null && values.Count > 0) lists.Add((key, values));
        }
        Put("geo_country", geoCountry);
        Put("geo_region", geoRegion);
        Put("geo_city", geoCity);
        Put("geo_operator", geoOperator);
        Put("type", type);
        Put("protocol", protocol);
        Lists = lists;
        CityRotation = cityRotation;
    }

    internal IReadOnlyList<(string Key, IReadOnlyList<string> Values)> Lists { get; }

    internal bool? CityRotation { get; }

    /// <summary>The JSON body form <c>{"geo_country": [...], …, "city_rotation": true}</c>; <c>null</c> when empty (omitted).</summary>
    internal Dictionary<string, object?>? Body()
    {
        var body = Lists.ToDictionary(l => l.Key, l => (object?)l.Values.ToArray());
        if (CityRotation != null) body["city_rotation"] = CityRotation.Value;
        return body.Count > 0 ? body : null;
    }
}

/// <summary>A JSON body: <see cref="Set"/> skips unset values, <see cref="Put"/> keeps <c>null</c> (meaningful in some bodies).</summary>
internal sealed class Body : Dictionary<string, object?>
{
    internal Body Set(string key, object? value)
    {
        if (value != null) this[key] = value;
        return this;
    }

    internal Body Put(string key, object? value)
    {
        this[key] = value;
        return this;
    }
}
