# cn.etetet.db

服务端 MongoDB 访问包。模型位于 Scripts/Model/Server，数据库操作位于 Scripts/Hotfix/Server。遵循 cn.etetet.harness 的 et-code、et-async 规范。

角色日志文档由 RoleJournalStore 独占维护。追加、接管与快照压缩都通过条件更新完成，禁止用通用 DBComponent.Save 覆盖该集合。
