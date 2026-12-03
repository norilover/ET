# cn.etetet.item

状态同步服中，地图收到背包变更后通过 InventorySettlement 提交区服事务。背包与业务操作结果在同一次多数派提交中生效。内部发奖必须使用原业务操作号重试；背包位置移动、使用、丢弃与整理支持显式操作号。普通单元测试的非持久化背包沿用现有 ItemHelper。
A2Map_GrantItemReward 是按角色投递的内网发奖 RPC，OperationId 由结算方在首次提交前固定，ItemConfigId 与 Count 由玩法在服务端确定。参数相同的重试返回原结果，参数不同返回 ERR_ItemOperationConflict。RoleInventoryResult 的主键包含角色、操作来源和操作号，收据持续保留。角色记录中的 Bag、BagRevision 与收据在一个 Mongo 多文档事务中确认，因此正式经济路径需要支持事务的副本集。已有 C2M 背包变更若未携带操作号，服务器可以原子执行这一次调用；跨调用幂等要求重试沿用原号。