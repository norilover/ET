# cn.etetet.login

登录包负责 Realm 签发 Gate 登录密钥、Gate 会话绑定及进图请求。修改数据库或异步登录逻辑前，读取 Harness 的 `et-code` 和 `et-async` 规范。

一个区服中的账号只绑定一个角色 ID。会话重连可以更换连接，不能重新分配角色 ID。
