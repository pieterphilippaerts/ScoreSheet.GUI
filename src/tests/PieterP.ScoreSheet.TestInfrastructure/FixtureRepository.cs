using System;
using System.IO;
using System.Xml;
using System.Xml.Serialization;
using PieterP.ScoreSheet.Model.Database.Entities;

namespace PieterP.ScoreSheet.TestInfrastructure
{
    public static class FixtureRepository
    {
        public static string PathFor(params string[] parts) =>
            Path.Combine(AppContext.BaseDirectory, "Fixtures", Path.Combine(parts));

        public static Match LoadMatch(string name) =>
            Match.FromFile(PathFor("Matches", name + ".ssjs")) ?? throw new InvalidDataException(name);

        public static T ReadResponse<T>(string file)
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            if (!reader.ReadToFollowing("Body", "http://schemas.xmlsoap.org/soap/envelope/"))
                throw new InvalidDataException("Missing SOAP body in " + file);
            reader.ReadStartElement();
            reader.MoveToContent();
            return (T)Payload<T>.Serializer.Deserialize(reader);
        }

        private static class Payload<T>
        {
            internal static readonly XmlSerializer Serializer = new XmlSerializer(typeof(T),
                new XmlRootAttribute(typeof(T).Name) { Namespace = "http://api.frenoy.net/TabTAPI" });
        }
    }
}
