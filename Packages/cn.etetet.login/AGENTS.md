# cn.etetet.login

状态同步登录链路由 Realm 选 Gate、Gate 验票及角色会话组成。正式服使用隔离的区数据库保存 GateRoleSession。仅显式继承 ServiceDiscoveryBootstrapSingleton 的测试 Fiber 使用内存身份。测试入口见 Test.md。
生产 Gate 在同区 Location 主节点完成一次真实查询后开放新登录，路由证明到期即停止签新票。启用 ET_MAINTENANCE_DIR 的 Gate 必须设置 ET_GATE_CAPACITY；兼容节点省略容量时，仅在已申报容量的候选未受理后选用。排空时同时核对内存计数以及本次启动仍在 Mongo 多数派有效的票据、会话。普通断线会条件交还原会话，地图按 OfflineGraceMilliseconds 为重连保留角色。
正式 Realm 首登以区库中的账号主键原子建角并保存 PBKDF2-SHA256 凭证；已有无凭证记录须通过已验证身份的迁移流程导入凭证，客户端不能补领。正式区账号需要非空密码。Gate 使用数据库时间判定租约，数据库不可用时停止受理持久账号登录。初始化消息日志时调用 LoginMessageLogHelper.IgnoreSensitiveMessages，服务端传入 typeof(G2R_GetLoginKey)。
