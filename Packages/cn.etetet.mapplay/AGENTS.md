# cn.etetet.mapplay

地图玩法层包。

- 依赖 `cn.etetet.map` 基础包。
- 承接地图场景初始化、客户端地图表现、地图内玩法编排。
- 承接 UnitInfo、客户端/服务端 Unit 组装、地图内玩法消息与表现事件。
- 不直接依赖 `cn.etetet.transfer`，传送业务包需要玩法组装时由 `transfer` 依赖本包。
- 可以依赖 `spell`、`item`、`quest`、`login`、`move` 等玩法包。
- 不允许被 `cn.etetet.map` 反向依赖。

## 状态同步服副本恢复

承载玩家的地图（含公共线和普通副本）建立区服 Mongo 实例租约。角色记录发布地图 Actor、实例租约号和写令牌，宿主超时后先持久封存已过期租约，撤掉该角色旧写权，再使用 Location 的旧 Actor 和锁令牌释放路由。恢复选择角色最近一次进入的非副本地图，出生位置沿用服务端 Unit 配置。测试入口为 MapPlay_RecoveryDestination_Test。