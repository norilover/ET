namespace ET.Server
{
    [ComponentOf(typeof(Scene))]
    public class RouterManagerAddressComponent : Entity, IAwake
    {
        public string Address { get; set; }
        public string DrainFile;
        public string Boot;
        public bool Ready;
        public int Pending;
    }
}
