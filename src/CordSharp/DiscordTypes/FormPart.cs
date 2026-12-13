using System.Net.Http;

namespace CordSharp.DiscordTypes
{
    public class FormPart
    {
        public string fileName;
        public HttpContent httpContent;
        public string name;

        public FormPart(HttpContent httpContent, string name, string fileName)
        {
            this.httpContent = httpContent;
            this.name = name;
            this.fileName = fileName;
        }
    }
}