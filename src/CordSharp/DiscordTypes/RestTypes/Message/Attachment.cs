using System.IO;
using System.Net.Http;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Attachment : DiscordObject
    {
        [JsonIgnore] public FormPart fileData;

        public string filename;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public int size;
        public string url;

        public Attachment(ulong id, string filename, string url, int size, string file)
        {
            this.id = id;
            this.filename = filename;
            this.url = url;
            this.size = size;


            if (file != null && File.Exists(file))
            {
                byte[] file_bytes = File.ReadAllBytes(file);
                fileData = new FormPart(new ByteArrayContent(file_bytes), $"files[{id}]", Path.GetFileName(file));
            }
        }

        public Attachment(ulong id, string filename, string url, int size, byte[] file)
        {
            this.id = id;
            this.filename = filename;
            this.url = url;
            this.size = size;

            if (file != null)
            {
                fileData = new FormPart(new ByteArrayContent(file, 0, file.Length), $"files[{id}]", filename);
            }
        }

        [JsonConstructor]
        public Attachment(ulong id, string filename, string url, int size)
        {
            this.id = id;
            this.filename = filename;
            this.url = url;
            this.size = size;
        }
    }
}