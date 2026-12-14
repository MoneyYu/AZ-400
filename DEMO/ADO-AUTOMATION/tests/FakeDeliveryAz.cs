using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

internal static class FakeDeliveryAz
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static string Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : "";
    }

    private static int Main(string[] args)
    {
        File.AppendAllText(Environment.GetEnvironmentVariable("AZ400_DELIVERY_LOG"), Json.Serialize(args) + Environment.NewLine);
        if (Value(args, "--organization") != "https://dev.azure.com/example" || Value(args, "--detect") != "false")
            return 1;
        if (args.Length >= 3 && args[0] == "repos" && args[1] == "pr" && args[2] == "list")
        {
            if (Value(args, "--project") != "P" || Value(args, "--status") != "all" ||
                Value(args, "--top") != "100" || Value(args, "--output") != "json") return 2;
            string mode = Environment.GetEnvironmentVariable("AZ400_DELIVERY_VERIFY_MODE");
            string project = mode == "foreign" ? "Other" : "P";
            int id = mode == "wrong-id" ? 43 : 42;
            bool firstPage = Value(args, "--skip") == "0";
            if ((mode == "page" && firstPage) || (mode == "repeat" && Value(args, "--skip") != "200") ||
                (mode == "oversized" && firstPage))
            {
                int count = mode == "oversized" ? 101 : 100;
                Console.Write(Json.Serialize(Enumerable.Range(1000, count).Select(n => new
                {
                    pullRequestId = n,
                    repository = new { project = new { id = "project-id", name = "P" } }
                }).ToArray()));
                return 0;
            }
            if (Value(args, "--skip") != (mode == "page" || mode == "oversized" ? "100" : "0")) return 2;
            Console.Write(Json.Serialize(new[] { new
            {
                pullRequestId = id,
                repository = new { project = new { id = "project-id", name = project } }
            } }));
            return 0;
        }
        if (args.Length == 12 && args[0] == "repos" && args[1] == "pr" &&
            args[2] == "policy" && args[3] == "queue" && Value(args, "--id") == "42" &&
            Value(args, "--evaluation-id") == "11111111-1111-1111-1111-111111111111" &&
            Array.IndexOf(args, "--project") < 0)
        {
            if (Environment.GetEnvironmentVariable("AZ400_DELIVERY_VERIFY_MODE") == "queue-503")
            {
                Console.Error.Write("503 response lost after queue");
                return 1;
            }
            Console.Write("{\"queued\":true}");
            return 0;
        }
        return 3;
    }
}
