# cn.etetet.actorlocation

## 包职责

- Actor Location 路由、锁、代理重试与 `MessageLocationSender`。
- Location 路由状态会持久化到 DB；修改持久化结构前必须设计迁移方案。

## 开发规则

- 修改本包代码前先遵守根目录 `AGENTS.md` 与 `Packages/cn.etetet.harness/AGENTS.md`。
- 所有命令必须使用 `pwsh`。
- 涉及 `ETTask` / `await` 后继续访问 Entity 时，必须使用 `EntityRef<T>` 重新获取。
- Location 锁必须使用 token 闭环：调用方使用 `LockWithToken` 获取 token，并调用带 `lockToken` 的 `UnLock`。
- 不要新增无 token 解锁路径；旧无 token API 只保留为编译期阻断入口。
- 不手工生成 `.meta`，不手工修改 `.csproj`。

## 测试入口

```powershell
dotnet build ET.sln
```

```powershell
"Test --Name=Actorlocation_.*" | dotnet ./Bin/ET.App.dll --SceneName=Test
```

## 区服主节点写权

生产 Location 只从同区候选选取主节点。区服 Mongo 库的 LocationPrimaryLease 使用数据库时间、启动实例与递增任期；每次路由读在事务中取得权威快照，更新和删除在事务中实际写同一租约行，避免隔离旧主覆盖新主。原 LocationInfo 集合格式保持兼容。新旧 Location 写入者不可同时上线；旧程序没有存储侧任期校验。生产环境要求支持事务的 Mongo 副本集。每区租约记录的写竞争需要用实际路由变更及查找峰值压测。

Actorlocation_PrimaryLeaseFencing_Test 在具有多数派的 Mongo 副本集上验证旧主更新和删除被拒绝。已有使用测试引导组件的测试场景仍可使用原有独立数据库测试。
