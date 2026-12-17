using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Elsa.Integration.ChatGpt.Model
{
    /// <summary>
    /// Request pro Chat Completions s vicedilnym obsahem zprav (text, obrazek, soubor - napr. PDF) a volitelnym strukturovanym vystupem (response_format).
    /// </summary>
    public class OpenAiMultimodalRequestBody
    {
        [JsonProperty("model")]
        public string Model { get; set; } = "gpt-4o";

        [JsonProperty("messages")]
        public List<Message> Messages { get; set; } = new List<Message>();

        [JsonProperty("temperature")]
        public float? Temperature { get; set; } = 0f;

        [JsonProperty("max_tokens")]
        public int? MaxTokens { get; set; } = 4000;

        /// <summary>
        /// Napr. { "type": "json_schema", "json_schema": { "name": ..., "strict": true, "schema": {...} } }
        /// </summary>
        [JsonProperty("response_format")]
        public JObject ResponseFormat { get; set; }

        public class Message
        {
            [JsonProperty("role")]
            public string Role { get; set; }

            [JsonProperty("content")]
            public List<ContentPart> Content { get; set; } = new List<ContentPart>();
        }

        public class ContentPart
        {
            [JsonProperty("type")]
            public string Type { get; set; }

            [JsonProperty("text")]
            public string Text { get; set; }

            [JsonProperty("image_url")]
            public ImageUrlPart ImageUrl { get; set; }

            [JsonProperty("file")]
            public FilePart File { get; set; }

            public static ContentPart ForText(string text)
            {
                return new ContentPart { Type = "text", Text = text };
            }

            public static ContentPart ForImage(string mimeType, byte[] content)
            {
                return new ContentPart
                {
                    Type = "image_url",
                    ImageUrl = new ImageUrlPart { Url = $"data:{mimeType};base64,{System.Convert.ToBase64String(content)}", Detail = "high" }
                };
            }

            public static ContentPart ForFile(string fileName, string mimeType, byte[] content)
            {
                return new ContentPart
                {
                    Type = "file",
                    File = new FilePart { FileName = fileName, FileData = $"data:{mimeType};base64,{System.Convert.ToBase64String(content)}" }
                };
            }
        }

        public class ImageUrlPart
        {
            [JsonProperty("url")]
            public string Url { get; set; }

            [JsonProperty("detail")]
            public string Detail { get; set; }
        }

        public class FilePart
        {
            [JsonProperty("filename")]
            public string FileName { get; set; }

            [JsonProperty("file_data")]
            public string FileData { get; set; }
        }
    }
}
