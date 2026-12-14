using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

// An offline process-level double. It deliberately implements only the calls under test.
internal static class FakeAz
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    private static Dictionary<string, object> state;
    private static string statePath;

    private static Dictionary<string, object> Obj(object value) { return (Dictionary<string, object>)value; }
    private static List<object> List(object value) { return ((object[])value).ToList(); }
    private static string Text(object value) { return value == null ? "" : Convert.ToString(value); }
    private static string Get(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : "";
    }
    private static Dictionary<string, string> Options(string[] args, string name)
    {
        var result = new Dictionary<string, string>();
        int index = Array.IndexOf(args, name);
        if (index < 0) return result;
        for (int i = index + 1; i < args.Length && !args[i].StartsWith("--"); i++)
        {
            int equals = args[i].IndexOf('=');
            if (equals > 0) result[args[i].Substring(0, equals)] = args[i].Substring(equals + 1);
        }
        return result;
    }
    private static Dictionary<string, object> D(params object[] entries)
    {
        var result = new Dictionary<string, object>();
        for (int i = 0; i < entries.Length; i += 2) result[(string)entries[i]] = entries[i + 1];
        return result;
    }
    private static List<object> Rows(string key) { return List(state[key]); }
    private static void PutRows(string key, List<object> rows) { state[key] = rows.ToArray(); }
    private static void Save() { File.WriteAllText(statePath, Json.Serialize(state)); }
    private static object Body(string[] args)
    {
        string path = Get(args, "--in-file");
        return path == "" ? null : Json.DeserializeObject(File.ReadAllText(path));
    }
    private static object Fail(string message)
    {
        state["invalidCalls"] = Convert.ToInt32(state["invalidCalls"]) + 1;
        throw new InvalidOperationException(message);
    }
    private static object Run(string[] args)
    {
        if (Get(args, "--organization") != "https://dev.azure.com/example" || Get(args, "--detect") != "false")
            return Fail("missing explicit organization or detect");
        bool invoke = args.Length > 1 && args[0] == "devops" && args[1] == "invoke";
        bool projectCommand = args.Length > 2 && args[0] == "devops" && args[1] == "project";
        if (!invoke && !projectCommand && Get(args, "--project") != "P") return Fail("missing explicit project");
        if (projectCommand && Get(args, "--project") != "") return Fail("unsupported project option");

        if (projectCommand && args[2] == "list")
            return D("value", state["project"] == null ? new object[0] : new[] { state["project"] });
        if (projectCommand && args[2] == "create")
        {
            if (state["project"] != null || Get(args, "--name") != "P" || Get(args, "--process") != "Agile") return Fail("invalid project create");
            state["project"] = D("id", "project-id", "name", "P", "state", "wellFormed", "description", Get(args, "--description"));
            return state["project"];
        }
        if (args.Length > 2 && args[0] == "devops" && args[1] == "team")
        {
            var teams = Rows("teams");
            if (args[2] == "list") return teams.ToArray();
            if (args[2] == "create")
            {
                var team = D("id", "team-" + (teams.Count + 1), "name", Get(args, "--name"));
                teams.Add(team); PutRows("teams", teams); return team;
            }
        }
        if (args.Length > 3 && args[0] == "boards" && args[1] == "area" && args[2] == "team")
        {
            string team = Get(args, "--team");
            if (team == "") return Fail("missing team");
            var mappings = Obj(state["teamAreas"]);
            if (!mappings.ContainsKey(team))
                mappings[team] = D("defaultValue", "P", "values", new object[] { D("value", "P", "includeChildren", false) });
            var mapping = Obj(mappings[team]);
            if (args[3] == "list") return mapping;
            if (args[3] == "add")
            {
                string path = Get(args, "--path");
                if (path == "" || Get(args, "--include-sub-areas") != "true") return Fail("invalid team area");
                var values = List(mapping["values"]);
                if (values.Any(x => Text(Obj(x)["value"]) == path)) return Fail("duplicate team area");
                values.Add(D("value", path, "includeChildren", true)); mapping["values"] = values.ToArray();
                return mapping;
            }
        }
        if (args.Length > 3 && args[0] == "boards" && args[1] == "iteration" && args[2] == "team")
        {
            string team = Get(args, "--team");
            if (team == "") return Fail("missing team");
            var mappings = Obj(state["teamIterations"]);
            var ids = mappings.ContainsKey(team) ? List(mappings[team]) : new List<object>();
            if (args[3] == "list") return ids.ToArray();
            if (args[3] == "add")
            {
                string id = Get(args, "--id");
                if (id == "" || ids.Any(x => Text(Obj(x)["id"]) == id)) return Fail("invalid team iteration");
                var row = D("id", id); ids.Add(row); mappings[team] = ids.ToArray(); return row;
            }
        }
        if (args.Length > 2 && args[0] == "boards" && args[1] == "work-item" && args[2] == "create")
        {
            string type = Get(args, "--type"), title = Get(args, "--title");
            if (type == "" || title == "") return Fail("missing work item type or title");
            var items = Rows("workItems");
            var fields = D("System.State", "New", "System.WorkItemType", type, "System.Title", title);
            foreach (var field in Options(args, "--fields")) fields[field.Key] = field.Value;
            if (!fields.ContainsKey("System.Tags")) return Fail("create must include seed tags");
            var item = D("id", items.Count + 1, "fields", fields, "relations", new object[0]);
            items.Add(item); PutRows("workItems", items);
            if (Environment.GetEnvironmentVariable("AZ400_FAKE_LOST_RESPONSE") == "1" && !(bool)state["lostResponse"])
            {
                state["lostResponse"] = true; Save();
                Console.Error.Write("503 response lost after create");
                Environment.Exit(1);
            }
            return item;
        }
        if (!invoke) return Fail("unsupported CLI command");
        var route = Options(args, "--route-parameters");
        if (!route.ContainsKey("project") || route["project"] != "project-id" || Get(args, "--project") != "")
            return Fail("invoke missing explicit project route");
        string area = Get(args, "--area"), resource = Get(args, "--resource"), method = Get(args, "--http-method");
        if (area == "wit" && resource == "classificationnodes")
        {
            string key = route["structureGroup"];
            var nodes = Rows(key);
            if (method == "GET") return D("children", nodes.ToArray());
            if (method == "POST")
            {
                var payload = Obj(Body(args));
                var node = D("name", payload["name"], "identifier", key + "-" + Text(payload["name"]));
                if (payload.ContainsKey("attributes")) node["attributes"] = payload["attributes"];
                nodes.Add(node); PutRows(key, nodes); return node;
            }
        }
        if (area == "wit" && resource == "queries")
        {
            if (route["query"] != "Shared Queries") return Fail("wrong query folder");
            var queries = Rows("queries");
            if (method == "GET") return D("children", queries.ToArray());
            if (method == "POST")
            {
                var query = Obj(Body(args)); queries.Add(query); PutRows("queries", queries); return query;
            }
        }
        if (area == "wit" && resource == "wiql" && method == "POST")
        {
            string wiql = Text(Obj(Body(args))["query"]);
            if (!wiql.Contains("[System.TeamProject] = 'P'") || !wiql.Contains("[System.Tags] CONTAINS 'az400-demo'"))
                return Fail("unscoped WIQL");
            state["lastWiql"] = wiql;
            return D("workItems", Rows("workItems").Select(x => (object)D("id", Obj(x)["id"])).ToArray());
        }
        if (area == "wit" && resource == "workitems")
        {
            var items = Rows("workItems");
            if (method == "GET")
            {
                int id = int.Parse(route["id"]);
                return items.Single(x => Convert.ToInt32(Obj(x)["id"]) == id);
            }
            Dictionary<string, object> item;
            if (method == "POST")
            {
                return Fail("use the direct work item create command");
            }
            else if (method == "PATCH")
            {
                if (!route.ContainsKey("id")) return Fail("update requires an ID");
                int id = int.Parse(route["id"]);
                item = Obj(items.Single(x => Convert.ToInt32(Obj(x)["id"]) == id));
            }
            else return Fail("unsupported work item operation");
            if (Get(args, "--media-type") != "application/json-patch+json") return Fail("wrong media type");
            var fields = Obj(item["fields"]);
            foreach (object part in (object[])Body(args))
            {
                var operation = Obj(part); string path = Text(operation["path"]);
                if (path.StartsWith("/fields/"))
                {
                    string key = path.Substring("/fields/".Length);
                    if (key == "System.State" && Text(fields["System.WorkItemType"]) == "Task" && Text(operation["value"]) == "Resolved")
                        return Fail("invalid Task state");
                    fields[key] = operation["value"];
                }
                else if (path == "/relations/-")
                {
                    var relation = Obj(operation["value"]);
                    int parentId = int.Parse(Text(relation["url"]).Split('/').Last());
                    if (!items.Any(x => Convert.ToInt32(Obj(x)["id"]) == parentId && parentId != Convert.ToInt32(item["id"])))
                        return Fail("parent must exist before child");
                    var relations = List(item["relations"]); relations.Add(relation); item["relations"] = relations.ToArray();
                }
                else return Fail("unexpected patch path");
            }
            PutRows("workItems", items);
            return item;
        }
        return Fail("unsupported REST route " + area + "/" + resource + " " + method);
    }
    private static int Main(string[] args)
    {
        File.AppendAllText(Environment.GetEnvironmentVariable("AZ400_FAKE_LOG"), Json.Serialize(args) + "\n");
        string retryPath = Environment.GetEnvironmentVariable("AZ400_FAKE_RETRY_PATH");
        if (!String.IsNullOrEmpty(retryPath))
        {
            int attempt = File.Exists(retryPath) ? int.Parse(File.ReadAllText(retryPath)) + 1 : 1;
            File.WriteAllText(retryPath, attempt.ToString());
            if (attempt <= 2)
            {
                string code = Environment.GetEnvironmentVariable("AZ400_FAKE_RETRY_CODE") ?? "429";
                Console.Error.Write(code + " transient failure"); return 1;
            }
        }
        if (Environment.GetEnvironmentVariable("AZ400_FAKE_ERROR") == "1")
        {
            Console.Error.Write("token=sample-token-value; Authorization: Bearer sample-token-value; PAT: sample-token-value");
            return 1;
        }
        if (Environment.GetEnvironmentVariable("AZ400_FAKE_PAGES") == "1")
        {
            bool second = Get(args, "--continuation-token") == "next-page";
            object result = second
                ? D("value", new object[] { D("name", "P", "id", "project-id") }, "continuationToken", null)
                : D("value", new object[] { D("name", "Other", "id", "other-id") }, "continuationToken", "next-page");
            Console.Write(Json.Serialize(result));
            return 0;
        }
        if (Environment.GetEnvironmentVariable("AZ400_FAKE_MODE") != "simulation") { Console.Write("{\"ok\":true}"); return 0; }
        statePath = Environment.GetEnvironmentVariable("AZ400_FAKE_STATE");
        state = File.Exists(statePath) ? Obj(Json.DeserializeObject(File.ReadAllText(statePath))) :
            D("project", null, "teams", new object[0], "areas", new object[0], "iterations", new object[0],
              "teamIterations", D(), "teamAreas", D(), "queries", new object[0], "workItems", new object[0],
              "lastWiql", "", "invalidCalls", 0, "lostResponse", false);
        try { object result = Run(args); Save(); Console.Write(Json.Serialize(result)); return 0; }
        catch (Exception ex) { Save(); Console.Error.Write(ex.Message); return 1; }
    }
}
