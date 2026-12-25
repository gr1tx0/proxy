using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

// Minimal local HTTP -> upstream HTTPS reverse proxy that accepts the
// internal self-signed certificate of the upstream MCP server.
// Usage: ptnad-proxy.exe <listenPort> <upstreamHost> <upstreamPort>
class Proxy
{
    static int listenPort;
    static string upstreamHost;
    static int upstreamPort;

    static void Main(string[] args)
    {
        listenPort = int.Parse(args[0]);
        upstreamHost = args[1];
        upstreamPort = int.Parse(args[2]);

        var listener = new TcpListener(IPAddress.Loopback, listenPort);
        listener.Start();
        Console.WriteLine("Listening on http://127.0.0.1:" + listenPort + " -> https://" + upstreamHost + ":" + upstreamPort);
        while (true)
        {
            TcpClient client = listener.AcceptTcpClient();
            Thread t = new Thread(delegate() { Handle(client); });
            t.IsBackground = true;
            t.Start();
        }
    }

    static void Handle(TcpClient client)
    {
        TcpClient upstream = null;
        try
        {
            NetworkStream cs = client.GetStream();
            byte[] headerBytes = ReadHeaders(cs);
            if (headerBytes == null) { client.Close(); return; }

            string headerText = Encoding.ASCII.GetString(headerBytes);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string requestLine = lines[0];
            string[] rl = requestLine.Split(' ');
            if (rl.Length < 3) { client.Close(); return; }
            string method = rl[0];
            string path = rl[1];

            long contentLength = -1;
            bool chunked = false;
            var forwarded = new List<string>();
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string name = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                string lower = name.ToLowerInvariant();
                if (lower == "host" || lower == "connection" || lower == "proxy-connection" || lower == "keep-alive" || lower == "expect" || lower == "upgrade")
                    continue;
                if (lower == "content-length") { long.TryParse(value, out contentLength); }
                if (lower == "transfer-encoding" && value.ToLowerInvariant().Contains("chunked")) chunked = true;
                forwarded.Add(name + ": " + value);
            }

            upstream = new TcpClient(upstreamHost, upstreamPort);
            SslStream ssl = new SslStream(upstream.GetStream(), false,
                delegate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors) { return true; });
            ssl.AuthenticateAsClient(upstreamHost, null, SslProtocols.Tls12 | SslProtocols.Tls11, false);

            StringBuilder sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
            sb.Append("Host: ").Append(upstreamHost).Append("\r\n");
            foreach (string h in forwarded) sb.Append(h).Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] outBytes = Encoding.ASCII.GetBytes(sb.ToString());
            ssl.Write(outBytes, 0, outBytes.Length);
            ssl.Flush();

            // Relay request body
            if (chunked)
            {
                RelayChunked(cs, ssl);
            }
            else if (contentLength > 0)
            {
                RelayFixed(cs, ssl, contentLength);
            }
            ssl.Flush();

            // Relay response raw until upstream closes
            byte[] buf = new byte[16384];
            while (true)
            {
                int n;
                try { n = ssl.Read(buf, 0, buf.Length); }
                catch { break; }
                if (n <= 0) break;
                try { cs.Write(buf, 0, n); cs.Flush(); }
                catch { break; }
            }
        }
        catch (Exception)
        {
            // ignore per-connection errors
        }
        finally
        {
            try { if (upstream != null) upstream.Close(); } catch { }
            try { client.Close(); } catch { }
        }
    }

    static byte[] ReadHeaders(NetworkStream s)
    {
        var ms = new MemoryStream();
        int state = 0;
        while (ms.Length < 1024 * 128)
        {
            int b = s.ReadByte();
            if (b < 0) return null;
            ms.WriteByte((byte)b);
            state = (b == '\r') ? (state == 0 || state == 2 ? state + 1 : 0)
                  : (b == '\n') ? (state == 1 || state == 3 ? state + 1 : 0) : 0;
            if (state == 4) return ms.ToArray();
        }
        return null;
    }

    static void RelayFixed(NetworkStream src, Stream dst, long count)
    {
        byte[] buf = new byte[16384];
        long left = count;
        while (left > 0)
        {
            int toRead = (int)Math.Min(buf.Length, left);
            int n = src.Read(buf, 0, toRead);
            if (n <= 0) break;
            dst.Write(buf, 0, n);
            left -= n;
        }
    }

    static void RelayChunked(NetworkStream src, Stream dst)
    {
        while (true)
        {
            string sizeLine = ReadLine(src);
            if (sizeLine == null) return;
            byte[] lineBytes = Encoding.ASCII.GetBytes(sizeLine + "\r\n");
            dst.Write(lineBytes, 0, lineBytes.Length);
            string sizePart = sizeLine.Split(';')[0].Trim();
            int size = Convert.ToInt32(sizePart, 16);
            if (size == 0)
            {
                // trailers until empty line
                while (true)
                {
                    string t = ReadLine(src);
                    if (t == null) return;
                    byte[] tb = Encoding.ASCII.GetBytes(t + "\r\n");
                    dst.Write(tb, 0, tb.Length);
                    if (t.Length == 0) return;
                }
            }
            RelayFixed(src, dst, size);
            byte[] crlf = new byte[2];
            int got = 0;
            while (got < 2)
            {
                int n = src.Read(crlf, got, 2 - got);
                if (n <= 0) return;
                got += n;
            }
            dst.Write(crlf, 0, 2);
        }
    }

    static string ReadLine(NetworkStream s)
    {
        var ms = new MemoryStream();
        int prev = -1;
        while (true)
        {
            int b = s.ReadByte();
            if (b < 0) return null;
            if (b == '\n' && prev == '\r')
            {
                byte[] all = ms.ToArray();
                return Encoding.ASCII.GetString(all, 0, Math.Max(0, all.Length - 1));
            }
            ms.WriteByte((byte)b);
            prev = b;
            if (ms.Length > 65536) return null;
        }
    }
}
