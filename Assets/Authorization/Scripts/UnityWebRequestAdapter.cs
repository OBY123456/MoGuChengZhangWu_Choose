using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace Encryption
{
    internal enum HTTPMethods { Get, Post }
    internal enum HTTPRequestStates { Queued, Processing, Finished, Error, Aborted, ConnectionTimedOut, TimedOut, InvalidResponse }

    // The response is valid for the duration of the completion callback.
    internal sealed class HTTPResponse
    {
        private readonly UnityWebRequest request;
        internal HTTPResponse(UnityWebRequest request) { this.request = request; }
        public int StatusCode => (int)request.responseCode;
        // 付款响应可能没有 NowDate。HTTP Date 为 GMT，统一换算到授权使用的北京时间。
        public string ServerDate
        {
            get
            {
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                return DateTimeOffset.TryParseExact(request.GetResponseHeader("Date"), "r", culture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var date) &&
                    date.UtcDateTime <= DateTime.MaxValue.AddHours(-8)
                    ? date.UtcDateTime.AddHours(8).ToString("yyyy-MM-dd HH:mm:ss", culture) : null;
            }
        }
        public ulong DownloadedBytes => request.downloadedBytes;
        public string DataAsText => request.downloadHandler is DownloadHandlerBuffer buffer ? buffer.text : string.Empty;
        public Texture2D DataAsTexture2D => request.result == UnityWebRequest.Result.Success
            && request.downloadHandler is DownloadHandlerTexture texture ? texture.texture : null;
    }

    internal sealed class HTTPRequest
    {
        private readonly Dictionary<string, string> headers = new Dictionary<string, string>();
        private readonly string url;
        private readonly HTTPMethods method;
        private readonly bool downloadTexture;
        private readonly Action<HTTPRequest, HTTPResponse> callback;
        private UnityWebRequest request;
        private UnityWebRequestAsyncOperation operation;
        private Action onFinished;

        public HTTPRequestStates State { get; private set; }
        public byte[] RawData { get; set; }

        public HTTPRequest(string url, HTTPMethods methodType, Action<HTTPRequest, HTTPResponse> callback, bool downloadTexture = false)
        {
            this.url = url;
            method = methodType;
            this.callback = callback;
            this.downloadTexture = downloadTexture;
        }

        public void SetHeader(string name, string value) { headers[name] = value; }

        public void Send(Action onFinished)
        {
            if (State != HTTPRequestStates.Queued) throw new InvalidOperationException("An HTTP request can only be sent once.");
            this.onFinished = onFinished;
            State = HTTPRequestStates.Processing;
            try
            {
                if (downloadTexture)
                {
                    request = UnityWebRequestTexture.GetTexture(url);
                }
                else
                {
                    request = new UnityWebRequest(url, method == HTTPMethods.Post ? UnityWebRequest.kHttpVerbPOST : UnityWebRequest.kHttpVerbGET);
                    request.downloadHandler = new DownloadHandlerBuffer();
                    if (method == HTTPMethods.Post) request.uploadHandler = new UploadHandlerRaw(RawData ?? Array.Empty<byte>());
                }

                foreach (var header in headers) request.SetRequestHeader(header.Key, header.Value);
                request.timeout = 30;
                operation = request.SendWebRequest();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[OBYFrame] 无法启动 HTTP 请求（" + exception.GetType().Name + "）。");
                Finish(HTTPRequestStates.InvalidResponse, null);
                return;
            }

            operation.completed += OnCompleted;
        }

        private void OnCompleted(AsyncOperation completedOperation)
        {
            // HTTP status errors are completed conversations.
            // Preserve that distinction so a server rejection never enables offline authorization.
            HTTPRequestStates state;
            switch (request.result)
            {
                case UnityWebRequest.Result.Success:
                case UnityWebRequest.Result.ProtocolError:
                    state = HTTPRequestStates.Finished;
                    break;
                case UnityWebRequest.Result.ConnectionError:
                    if (request.responseCode > 0)
                    {
                        state = HTTPRequestStates.InvalidResponse;
                        break;
                    }
                    state = request.error?.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0
                        || request.error?.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0
                        ? HTTPRequestStates.TimedOut : HTTPRequestStates.Error;
                    break;
                default:
                    state = HTTPRequestStates.InvalidResponse;
                    break;
            }

            Finish(state, new HTTPResponse(request));
        }

        private void Finish(HTTPRequestStates state, HTTPResponse response)
        {
            State = state;
            onFinished?.Invoke();
            onFinished = null;
            try
            {
                callback?.Invoke(this, response);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                DisposeRequest();
            }
        }

        public void Abort()
        {
            if (State != HTTPRequestStates.Processing) return;
            State = HTTPRequestStates.Aborted;
            onFinished = null;
            DisposeRequest();
        }

        private void DisposeRequest()
        {
            if (operation != null) operation.completed -= OnCompleted;
            operation = null;
            request?.Dispose();
            request = null;
        }
    }
}
