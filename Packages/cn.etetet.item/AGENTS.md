# cn.etetet.item

背包的服务端业务在 Scripts/Hotfix/Server，模型在 Scripts/Model。遵循 Harness 的 et-code、et-async 和协议导出规则。

持久角色的背包写 RPC 使用 ItemJournalExecutor 串行执行。先校验业务条件，再同步修改物品，通过 ItemHelper 登记最终结果；读 RPC 使用相同的执行器读取已提交状态。
