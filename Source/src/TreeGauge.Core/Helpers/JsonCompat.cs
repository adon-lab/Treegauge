using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TreeGaugeCore
{
    /// <summary>
    /// Sérialiseur JSON moderne basé sur System.Text.Json (.NET 8) offrant une compatibilité
    /// complète avec l'ancien JavaScriptSerializer (y compris les graphes dynamiques
    /// Dictionary&lt;string, object&gt; / object[] utilisés par I18nBundle.json, SharePoint REST et l'historique).
    /// </summary>
    public sealed class JsonCompatSerializer
    {
        private static readonly JsonSerializerOptions DefaultOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = 64,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public int MaxJsonLength { get; set; } = 32 * 1024 * 1024;
        public int RecursionLimit { get; set; } = 64;

        public string Serialize(object value)
        {
            if (value == null) return "null";
            return JsonSerializer.Serialize(value, value.GetType(), DefaultOptions);
        }

        public object DeserializeObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                MaxDepth = Math.Max(16, RecursionLimit),
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            return ConvertElement(doc.RootElement, useArrayList: false);
        }

        public T Deserialize<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return default(T);

            if (typeof(T) == typeof(Dictionary<string, object>))
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    MaxDepth = Math.Max(16, RecursionLimit),
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
                object obj = ConvertElement(doc.RootElement, useArrayList: true);
                return obj is Dictionary<string, object> d ? (T)(object)d : default(T);
            }

            if (typeof(T) == typeof(List<Dictionary<string, object>>))
            {
                object obj = DeserializeObject(json);
                if (obj is object[] arr)
                {
                    var list = new List<Dictionary<string, object>>(arr.Length);
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] is Dictionary<string, object> d) list.Add(d);
                    }
                    return (T)(object)list;
                }
                return default(T);
            }

            if (typeof(T) == typeof(object))
            {
                return (T)DeserializeObject(json);
            }

            return JsonSerializer.Deserialize<T>(json, DefaultOptions);
        }

        private static object ConvertElement(JsonElement el, bool useArrayList)
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.Object:
                    var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var prop in el.EnumerateObject())
                        dict[prop.Name] = ConvertElement(prop.Value, useArrayList);
                    return dict;

                case JsonValueKind.Array:
                    if (useArrayList)
                    {
                        var al = new ArrayList();
                        foreach (var item in el.EnumerateArray())
                            al.Add(ConvertElement(item, true));
                        return al;
                    }
                    else
                    {
                        var list = new List<object>();
                        foreach (var item in el.EnumerateArray())
                            list.Add(ConvertElement(item, false));
                        return list.ToArray();
                    }

                case JsonValueKind.String:
                    return el.GetString();

                case JsonValueKind.Number:
                    if (el.TryGetInt32(out int i32)) return i32;
                    if (el.TryGetInt64(out long i64)) return i64;
                    if (el.TryGetDouble(out double d)) return d;
                    return el.GetDecimal();

                case JsonValueKind.True:
                    return true;

                case JsonValueKind.False:
                    return false;

                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                default:
                    return null;
            }
        }
    }
}
