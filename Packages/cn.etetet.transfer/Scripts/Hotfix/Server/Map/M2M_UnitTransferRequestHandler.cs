using System;

namespace ET.Server
{
    [MessageHandler(SceneType.Map)]
    public class M2M_UnitTransferRequestHandler: MessageHandler<Scene, M2M_UnitTransferRequest, M2M_UnitTransferResponse>
    {
        protected override async ETTask Run(Scene scene, M2M_UnitTransferRequest request, M2M_UnitTransferResponse response)
        {
            if (request.MoveId != 0)
            {
                EntityRef<Scene> sceneRef = scene;
                using var incomingLock = await scene.CoroutineLockComponent.Wait(CoroutineLockType.PrepareIncomingMove, request.RoleId);
                scene = sceneRef;
                if (!MapInstanceLeaseHelper.CanServe(scene)) throw new RpcException(ErrorCode.ERR_Timeout, "Map lease expired");
                Unit candidate = scene.GetComponent<UnitComponent>().Get(request.RoleId);
                if (candidate != null)
                {
                    MapWriterComponent existing = candidate.GetComponent<MapWriterComponent>();
                    if (existing == null || existing.PendingMove != request.MoveId && existing.Token != request.MoveId)
                    {
                        if (existing == null)
                            throw new RpcException(ErrorCode.ERR_Cancel, "Active role already exists in this map");
                        EntityRef<Unit> candidateRef = candidate;
                        if (!await MapRoleProgressStore.IsObsoleteCandidate(candidate))
                            throw new RpcException(ErrorCode.ERR_Cancel, "Another transfer owns the target slot");
                        candidate = candidateRef;
                        candidate?.GetParent<UnitComponent>().Remove(request.RoleId);
                        candidate = null;
                    }
                    else if (existing.PendingMove == 0)
                    {
                        response.NewActorId = candidate.GetActorId();
                        return;
                    }
                }

                scene = sceneRef;
                candidate ??= Attach(scene, request);
                MapWriterComponent writer = candidate.GetComponent<MapWriterComponent>();
                if (writer == null || candidate.Id != request.RoleId || writer.PendingMove != request.MoveId)
                    throw new RpcException(ErrorCode.ERR_Cancel, "Transfer identity does not match snapshot");
                writer.Incoming = true;
                writer.ChangeScene = request.ChangeScene;
                EntityRef<Unit> staged = candidate;
                try
                {
                    await PlayerRecoveryHelper.ActivateMap(candidate);
                }
                catch (RpcException e) when (e.Error == ErrorCode.ERR_Cancel)
                {
                    candidate = staged;
                    // Only a majority read proving this exact actor obsolete permits local cleanup.
                    if (candidate != null && await MapRoleProgressStore.IsObsoleteCandidate(candidate))
                    {
                        candidate = staged;
                        candidate?.GetParent<UnitComponent>().Remove(request.RoleId);
                    }
                    throw;
                }
                candidate = staged;
                response.NewActorId = candidate.GetActorId();
                return;
            }

            Unit unit = Attach(scene, request);
            TransferArrival.Publish(unit, request.ChangeScene);
            response.NewActorId = unit.GetActorId();
        }

        private static Unit Attach(Scene scene, M2M_UnitTransferRequest request)
        {
            UnitComponent units = scene.GetComponent<UnitComponent>();
            Unit unit = request.Unit;
            if (unit == null)
            {
                unit = MongoHelper.Deserialize<Unit>(request.UnitBytes);
                units.AddChild(unit);
                foreach (byte[] bytes in request.EntityBytes)
                {
                    unit.AddComponent(MongoHelper.Deserialize<Entity>(bytes));
                }
            }
            else
            {
                units.AddChild(unit);
            }
            units.Add(unit);
            unit.AddComponent<MailBoxComponent, int>(MailBoxType.OrderedMessage);
            return unit;
        }
    }
}
