using System;
using System.Security.Cryptography;

namespace ET
{
    public static class OperationIdGenerator
    {
        // 客户端没有唯一的服务端 Process 编号。操作号只在一个业务意图开始时生成。
        public static long NewId()
        {
            byte[] bytes = new byte[sizeof(long)];
            using RandomNumberGenerator random = RandomNumberGenerator.Create();
            long id;
            do
            {
                random.GetBytes(bytes);
                id = BitConverter.ToInt64(bytes, 0) & long.MaxValue;
            }
            while (id == 0);
            return id;
        }
    }
}
