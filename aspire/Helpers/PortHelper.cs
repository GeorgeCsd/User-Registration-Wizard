using System.Net;
using System.Net.Sockets;

namespace Aspire.Helpers;

internal static class PortHelper
{
    /// <summary>
    /// Returns if a specific port is in use
    /// </summary>
    /// <param name="port">Port to check</param>
    /// <returns>True if port is in use, false if not</returns>
    internal static bool IsPortInUse(int port)
    {
        try
        {
            using var tcpListener = new TcpListener(IPAddress.Loopback, port);
            tcpListener.Start();
            tcpListener.Stop();
            return false;
        }
        catch (SocketException)
        {
            return true;
        }
    }
}
