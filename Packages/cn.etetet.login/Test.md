# Gate 会话验证

- 单个 Key 第一次消费成功，第二次消费失败。
- `Login_GateDrainAdmission_Test` 验证未就绪拒签、并发名额、排空前票据和在途清零。
- `Login_GateLeaseTakeover_Test` 验证主动交还无需等待租约到期，旧代迟到交还不得撤销新代。
- 两个 Gate 竞争同账号时只有一个未过期持有者。租约过期后接管保留 RoleId 并推进 Epoch。
- 相同登录意图在未兑换时重取原票；已兑换票不得重新激活连接。
- 旧 Session 销毁不移除新 Session 的绑定，续租失败后旧连接截止并断开。