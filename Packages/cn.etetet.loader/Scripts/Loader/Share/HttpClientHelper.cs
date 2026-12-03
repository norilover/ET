using System;
using System.IO;
using System.Net.Http;
using System.Threading;

namespace ET
{
    public static partial class HttpClientHelper
    {
        public static async ETTask<string> Get(string link)
        {
            return await Get(link, 0);
        }

        public static async ETTask<string> Get(string link, int timeoutSeconds)
        {
            try
            {
#if UNITY_WEBGL // 这里只能限制WEBGL, 因为NetClient Fiber会调用，如果改成UNITY会导致不是在主线程使用
                using UnityEngine.Networking.UnityWebRequest req = UnityEngine.Networking.UnityWebRequest.Get(link);
                if (timeoutSeconds > 0) req.timeout = timeoutSeconds;
                await req.SendWebRequest();
                if (timeoutSeconds > 0 && (req.responseCode < 200 || req.responseCode >= 300))
                    throw new HttpRequestException($"HTTP status {req.responseCode}");
                return req.downloadHandler.text;
#else
                using HttpClient httpClient = new();
                if (timeoutSeconds > 0) httpClient.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
                using HttpResponseMessage response = await httpClient.GetAsync(link);
                if (timeoutSeconds > 0) response.EnsureSuccessStatusCode();
                string result = await response.Content.ReadAsStringAsync();
                return result;
#endif
            }
            catch (Exception e)
            {
                throw new HttpRequestException($"HTTP request failed: {link.Split('?')[0]}", e);
            }
        }
    }
}