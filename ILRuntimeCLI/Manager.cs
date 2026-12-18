using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace ILRuntimeDebugEngine;

sealed record Host(string Ip, int Port, string Project = null, string Machine = null, int? Pid = null)
{
    public static Host Direct(string address)
    {
        int colon = address.LastIndexOf(':');
        if (colon < 1) throw new ArgumentException("Expected HOST:PORT");
        var ip = Dns.GetHostAddresses(address[..colon], AddressFamily.InterNetwork).Distinct().Single();
        return new Host(ip.ToString(), ushort.Parse(address[(colon + 1)..]));
    }

    public static Host[] Discover(Arguments a)
    {
        var localAddresses = a.Command == "discover" && !a.Has("all")
            ? NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(u => u.Address).ToHashSet()
            : null;
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, a.Number("port", 56000, 1)));
        var results = new HashSet<Host>();
        long end = Environment.TickCount64 + a.Timeout;
        while (Environment.TickCount64 < end && udp.Client.Poll(TimeSpan.FromMilliseconds(end - Environment.TickCount64), SelectMode.SelectRead))
        {
            IPEndPoint source = null;
            var packet = udp.Receive(ref source);
            if (localAddresses != null && !IPAddress.IsLoopback(source.Address) && !localAddresses.Contains(source.Address))
                continue;
            using var r = new BinaryReader(new MemoryStream(packet));
            string ReadText() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt16()));
            string project = ReadText(), machine = ReadText();
            int pid = r.ReadInt32(), port = r.ReadInt32();
            results.Add(new Host(source.Address.ToString(), port, project, machine, pid));
        }
        return results.ToArray();
    }
}

sealed class Manager(Action disconnected)
{
    readonly Dictionary<int, Session> sessions = new();
    // Keep IDs sequential within a manager, with a fresh starting point on restart.
    int current, next = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 1_000_000);

    public bool HasActiveSessions
    {
        get { lock (sessions) return sessions.Values.Any(s => s.Alive); }
    }

    Host Find(Arguments a)
    {
        if (a.Items.Count > 0) return Host.Direct(a.Items[0]);
        bool Matches(Host host) => a.Has("pid") ? host.Pid == int.Parse(a["pid"]) : host.Project == a["project"];
        var existing = sessions.Values.Where(s => s.Alive && Matches(s.Host)).ToArray();
        if (existing.Length == 1) return existing[0].Host;
        if (existing.Length > 1) throw new ArgumentException("Multiple sessions match. Use a session ID.");
        var matches = Host.Discover(a).Where(Matches).ToArray();
        if (matches.Length != 1) throw new ArgumentException($"Found {matches.Length} matching Hosts. Specify HOST:PORT.");
        return matches[0];
    }

    public object Run(Arguments a)
    {
        Session selected;
        lock (sessions)
        {
            switch (a.Command)
            {
                case "sessions":
                    return new { current, sessions = sessions.Values.Select(s => s.Info).ToArray() };
                case "shutdown":
                    if (sessions.Values.Any(s => s.Alive)) throw new InvalidOperationException("Detach active sessions first.");
                    return new { shutdown = true };
                case "attach":
                    var target = Find(a);
                    var match = sessions.Values.SingleOrDefault(s => s.Alive && s.Host.Ip == target.Ip && s.Host.Port == target.Port);
                    if (match == null)
                    {
                        match = new Session(checked(next++), target, a.Timeout);
                        match.OnDisconnected += disconnected;
                        sessions.Add(match.Id, match);
                    }
                    current = match.Id;
                    return match.Info;
                case "detach" when a.Has("all"):
                    foreach (var s in sessions.Values) s.Close();
                    sessions.Clear();
                    current = 0;
                    return new { detached = "all" };
            }
            int id = a.Command == "use" ? int.Parse(a.Items[0]) : a.Number("session", current);
            if (!sessions.TryGetValue(id, out selected)) throw new IOException("No session. Run attach.");
            if (a.Result != null) a.Result.session = id;
            if (a.Command == "detach")
            {
                sessions.Remove(id);
                selected.Close();
                if (id == current) current = 0;
                return new { detached = id };
            }
            if (!selected.Alive) throw new IOException("Session disconnected. Attach again.");
            if (a.Command == "use")
            {
                current = id;
                return selected.Info;
            }
        }
        if (a.Command == "wait") return selected.Run(a);
        lock (selected) return selected.Run(a);
    }
}
