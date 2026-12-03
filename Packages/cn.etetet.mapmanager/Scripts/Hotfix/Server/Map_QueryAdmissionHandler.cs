namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class Map_QueryAdmissionHandler : MessageHandler<Scene, Map_QueryAdmission, Map_QueryAdmissionResponse>
    {
        protected override async ETTask Run(Scene root, Map_QueryAdmission request, Map_QueryAdmissionResponse response)
        {
            response.HostDraining = MapHostAdmission.LocalProcessDraining();
            MapInstanceLeaseComponent lease = root.GetComponent<MapInstanceLeaseComponent>();
            if (lease == null)
            {
                response.Accepting = root.Fiber().GetSingleton<ServiceDiscoveryBootstrapSingleton>() != null;
                return;
            }

            long leaseId = lease.LeaseId;
            response.LeaseId = leaseId;
            response.Accepting = MapInstanceLeaseHelper.CanServe(root);
            if (!response.Accepting)
                response.Retired = await MapInstanceLeaseHelper.HasExpired(root, leaseId);
        }
    }
}