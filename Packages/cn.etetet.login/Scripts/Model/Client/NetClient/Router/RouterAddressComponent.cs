using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace ET.Client
{
    [ComponentOf(typeof(Scene))]
    public class RouterAddressComponent: Entity, IAwake<string>
    {
        public AddressFamily AddressFamily { get; set; }
        public string Address;
        public readonly List<string> DirectoryEndpoints = new();
        public int DirectoryIndex;
        public const int DirectoryTimeoutSeconds = 5;
        public List<string> Realms { get; set; } = new();
        public List<string> Routers { get; set; } = new();
        public int RouterIndex;
        public const int MaxRoutesPerPass = 3;
        public const int RefreshIntervalMs = 5 * 60 * 1000;
    }
}