using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Sanctuary.Backend
{
    /// <summary>Result of one API call. Body is the raw JSON (may be empty).</summary>
    public struct ApiResult
    {
        public long StatusCode;
        public string Body;
        public string NetworkError;

        public bool IsNetworkError => !string.IsNullOrEmpty(NetworkError);
        public bool IsSuccess => !IsNetworkError && StatusCode >= 200 && StatusCode < 300;

        public T Parse<T>() => string.IsNullOrEmpty(Body) ? default : JsonUtility.FromJson<T>(Body);
    }

    /// <summary>Small coroutine-based HTTP client for the Sanctuary API.</summary>
    public static class ApiClient
    {
        public static IEnumerator Get(string path, string sessionToken, Action<ApiResult> done)
        {
            using var request = UnityWebRequest.Get(BackendSettings.BaseUrl + path);
            yield return Send(request, sessionToken, done);
        }

        public static IEnumerator PostJson(string path, object body, string sessionToken, Action<ApiResult> done)
        {
            var json = body == null ? "{}" : JsonUtility.ToJson(body);
            using var request = new UnityWebRequest(BackendSettings.BaseUrl + path, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            request.SetRequestHeader("Content-Type", "application/json");
            yield return Send(request, sessionToken, done);
        }

        private static IEnumerator Send(UnityWebRequest request, string sessionToken, Action<ApiResult> done)
        {
            request.timeout = 20;
            if (!string.IsNullOrEmpty(sessionToken))
            {
                request.SetRequestHeader("Authorization", "Bearer " + sessionToken);
            }
            if (LocalDevCertificateHandler.ShouldUse(request.uri))
            {
                request.certificateHandler = new LocalDevCertificateHandler();
            }

            yield return request.SendWebRequest();

            var networkFailed = request.result == UnityWebRequest.Result.ConnectionError
                                || request.result == UnityWebRequest.Result.DataProcessingError;
            done(new ApiResult
            {
                StatusCode = request.responseCode,
                Body = request.downloadHandler?.text,
                NetworkError = networkFailed ? request.error : null,
            });
        }
    }

    /// <summary>
    /// Lets the Editor and development builds talk to the local API's ASP.NET development certificate.
    /// Only ever applies to localhost, and never in release builds.
    /// </summary>
    public class LocalDevCertificateHandler : CertificateHandler
    {
        public static bool ShouldUse(Uri uri)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return uri != null && uri.Scheme == Uri.UriSchemeHttps && (uri.Host == "localhost" || uri.Host == "127.0.0.1");
#else
            return false;
#endif
        }

        protected override bool ValidateCertificate(byte[] certificateData) => true;
    }
}
