# cn.etetet.mapmanager

MapManager 按区分配地图。默认模式在本进程创建地图。跨机模式在同区使用 `ET_MAP_ROLE=allocator` 的主备分配器与 `ET_MAP_ROLE=host` 的地图宿主，所有进程连接同一支持多数派事务的区服库。新宿主通过 `ET_MAP_HOST_SLOTS` 声明容量，`ET_MAP_HOST_TYPES` 可选，逗号分隔，默认支持 Normal、Line、Copy。正整数容量文件 `ET_MAP_HOST_SLOTS_FILE` 可在线覆盖槽位，取值零暂停新分配。

分配器保留同一 AllocationId 的业务参数。回包未知时，沿原号查持久归属；宿主明确未创建时可把该操作重新绑定到有容量的兼容宿主。已准入的操作始终绑定原地图实例。实际地图 Fiber 确认就绪，分配事务写入有效地图租约后才对外发布 Actor。宿主每次启动获取独立租约，子地图数据库租约不能超过宿主确认的到期时间。

设置 `ET_MAINTENANCE_DIR` 时使用统一的 `drain` 标记和本地状态文件。单独配置时，宿主和分配器可分别使用 `ET_MAP_HOST_DRAIN_FILE` 和 `ET_MAP_ALLOCATOR_DRAIN_FILE`。地图宿主拒绝新分配，活动 Fiber 和在途建图归零后发布 MapHostDrained。主分配器等同区备用就绪、在途请求结束后，通过一次条件写交还任期；看到接替者以新任期对外公布就绪后，才发布 MapAllocatorDrained。没有接替者时，旧主继续服务并报告仍在等待。

MapManager_DrainHandoff_Test 覆盖明确拒绝后同号改派、已准入结果的重放、任期交接和类型过滤；涉及事务的断言使用 MongoDB 副本集。
