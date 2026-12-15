using System;
using System.IO;
using System.Text.Json;
using SeoulDrive.EditorTools;

namespace SeoulDrive
{
    // This project links the simulation sources directly. Only data access
    // and editor logging are replaced when running without a Unity player.
    internal static class JsonUtility
    {
        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true,
        };

        public static T FromJson<T>(string data) => JsonSerializer.Deserialize<T>(data, Options);
    }

    internal sealed class TextAsset
    {
        public string text;
    }

    internal static class Resources
    {
        public static TextAsset Load<T>(string path)
        {
            var file = Path.Combine("Assets/Resources", path + ".json");

            return new TextAsset { text = File.ReadAllText(file) };
        }
    }

    internal static class Debug
    {
        internal static void Log(object value) => Console.WriteLine(value);
    }

    internal static class Offline
    {
        static int Main(string[] args)
        {
            try
            {
                if (args[0].Equals("MetroBake", StringComparison.OrdinalIgnoreCase))
                {
                    RegionalStudy.Bake();

                    return 0;
                }

                if (args[0].Equals("MetroTraffic", StringComparison.OrdinalIgnoreCase))
                {
                    RegionalTraffic.Run();

                    return 0;
                }

                if (args[0].Equals("MetroTest", StringComparison.OrdinalIgnoreCase))
                {
                    RegionalStudy.Measure(int.Parse(args[1]), int.Parse(args[2]));

                    return 0;
                }

                if (args[0].Equals("ArrivalTest", StringComparison.OrdinalIgnoreCase))
                {
                    ArrivalStudy.Measure(int.Parse(args[1]), int.Parse(args[2]));

                    return 0;
                }

                if (args[0].Equals("DeliveryTest", StringComparison.OrdinalIgnoreCase))
                {
                    DeliveryStudy.Measure();

                    return 0;
                }

                SweepChecks.Run();

                if (!string.Equals(args[0], "Verify", StringComparison.OrdinalIgnoreCase))
                {
                    var suite = Enum.Parse<TrafficSweep.Group>(args[0], true);

                    TrafficSweep.Run(suite, "dotnet", int.Parse(args[1]), int.Parse(args[2]));
                }

                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);

                return 1;
            }
        }
    }
}
