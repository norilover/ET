# cn.etetet.transfer

传送业务包。

- 承载地图传送编排、客户端切场景、传送协程锁、传送规则表与传送协议源文件。
- 本包是上层传送业务包，可以依赖 `mapplay` 并调用地图玩法的 Unit 组装逻辑。
- 客户端切场景事件类型与发布点归本包；具体 UI/表现订阅放在上层表现包（如 `statesync`），由上层包显式依赖本包。
- Gate 的 `C2G_EnterMapHandler` 属于 `login`，不放在本包；login 按 Location 现有路由选择重绑或创建临时 Map Fiber，向地图发送内部进图消息。
- `robot`、`test`、`statesync` 等需要传送能力的包应显式依赖本包。
- 持久角色重绑必须匹配 Gate 实例和会话代次；旧副本超时后，仅可在多数派确认撤权并条件释放原路由后重建。
- 会话代次边界回归用例为 Transfer_SessionFence_Test。

持久角色传送先记录 Move.Id 和源快照，目标取得写令牌后由 Location 将源路由更新与日志完成放进同一区服事务。Unit 的 PendingMove 非零时拒绝玩家输入；客户端收到完整快照后才恢复操作。Transfer_PendingMoveRecovery_Test 在 Mongo 副本集上检查准备取消、目标确认、重放及事务回滚。恢复入口为重新登录和源进程的传送异常处理。
