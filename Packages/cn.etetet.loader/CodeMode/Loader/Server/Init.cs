using System;
using CommandLine;

namespace ET
{
    public class Init
    {
        public void Start()
        {
            try
            {
                AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
                {
                    Log.Error(e.ExceptionObject.ToString());
                };

                // 命令行参数
                string[] arguments = Environment.GetCommandLineArgs();
                string replicaIndex = Environment.GetEnvironmentVariable("ET_REPLICA_INDEX");
                bool explicitIndex = Array.Exists(arguments, argument => argument == "--ReplicaIndex" ||
                        argument.StartsWith("--ReplicaIndex=", StringComparison.Ordinal));
                bool managed = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ET_MAINTENANCE_DIR")) || replicaIndex != null;
                if (managed && (!explicitIndex && replicaIndex == null || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ET_SERVER_ID_BLOCK_SIZE"))))
                    throw new ArgumentException("Managed servers require a replica index and ET_SERVER_ID_BLOCK_SIZE.");
                if (replicaIndex != null && !explicitIndex)
                {
                    if (!int.TryParse(replicaIndex, out int ordinal) || ordinal < 0)
                        throw new ArgumentException("ET_REPLICA_INDEX must be a non-negative integer.");
                    Array.Resize(ref arguments, arguments.Length + 1);
                    arguments[arguments.Length - 1] = $"--ReplicaIndex={ordinal}";
                }
                Parser.Default.ParseArguments<Options>(arguments)
                        .WithNotParsed(error => throw new Exception($"命令行格式错误! {error}"))
                        .WithParsed((o) => World.Instance.AddSingleton(o));

                // 测试用例使用单线程模式，方便重置测试环境
                if (Options.Instance.SceneName == "Test")
                {
                    Options.Instance.SingleThread = 1;
                    Options.Instance.Console = 1;
                }
                
                World.Instance.AddSingleton<Logger>().Log = new NLogger(Options.Instance.SceneName);
				
                ETTask.ExceptionHandler += Log.Error;
                
                World.Instance.AddSingleton<TimeInfo>();
                World.Instance.AddSingleton<FiberManager>();
                World.Instance.AddSingleton<CodeLoader>().Start();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                throw;
            }
        }

        public void Update()
        {
            FiberManager.Instance.Update();
        }

        public void LateUpdate()
        {
            FiberManager.Instance.LateUpdate();
        }
    }
}