/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Networking;
using WebP.Experiment.Animation;
#if !UNITY_WEBGL
using System.Threading;
using System.Threading.Tasks;
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
using ICSharpCode.SharpZipLib.Core;
#endif

namespace UnityExtensionMethods
{
    [NoAutoStaticsCleanup]
    public static class UnityFileMethods
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        public const string AndroidStreamingAssetsDirectory = "assets/";
        public const string AndroidStreamingAssetsInternalDataDirectory = "assets/bin/";
#endif
        private const string DirectorySeparator = "/";
        public const string FilePrefix = "file://";
        public const string MetaExtension = ".meta";
        public const string ZipExtension = ".zip";
        public const string JsonExtension = ".json";
        private const int MaxRetries = 3;
        public const string CgsGamesProxyPrefix = "https://cgs.games/api/proxy/";
        private const string HttpsPrefix = "https://";
        private const string HttpPrefix = "http://";
        private const string ImageDecodeErrorMessage = "CreateSprite::DecodeFailed:";
        private const string ImageReadErrorMessage = "ReadImageFileBytes::ReadFailed:";
#if !UNITY_WEBGL
        private static readonly SemaphoreSlim ImageFileReads = new(5);
#endif

        public static string ToCgsGamesProxyUrl(string url)
        {
            if (string.IsNullOrEmpty(url))
                return url;

            var target = url;
            bool trimmed;
            do
            {
                trimmed = true;
                if (target.StartsWith(CgsGamesProxyPrefix))
                    target = target[CgsGamesProxyPrefix.Length..];
                else if (target.StartsWith(HttpsPrefix))
                    target = target[HttpsPrefix.Length..];
                else if (target.StartsWith(HttpPrefix))
                    target = target[HttpPrefix.Length..];
                else
                    trimmed = false;
            } while (trimmed);

            return CgsGamesProxyPrefix + target;
        }

        public static string GetSafeFilePath(string filePath)
        {
            return !string.IsNullOrEmpty(filePath)
                ? string.Join("_", filePath.Split(Path.GetInvalidPathChars()))
                : string.Empty;
        }

        public static string GetSafeFileName(string fileName)
        {
            return !string.IsNullOrEmpty(fileName)
                ? string.Join("_", fileName.Split(Path.GetInvalidFileNameChars()))
                : string.Empty;
        }

        private static string ValidatePath(string path, bool addEndDelimiter = true)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            var pathTemp = path.Trim();

            // ReSharper disable once JoinDeclarationAndInitializer
            string result;
#if UNITY_STANDALONE_WIN
            result = pathTemp.Replace('/', '\\');
            if (addEndDelimiter && !result.EndsWith("\\"))
                result += "\\";
#else
            result = pathTemp.Replace('\\', '/');
            if (addEndDelimiter && !result.EndsWith("/"))
                result += "/";
#endif

            return string.Join(string.Empty, result.Split(Path.GetInvalidPathChars()));
        }

        public static string ValidateFile(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            var result = ValidatePath(path);

            if (result.EndsWith("\\") || result.EndsWith("/"))
                result = result[..^1];

            // ReSharper disable once JoinDeclarationAndInitializer
            string fileName;
#if UNITY_STANDALONE_WIN
            fileName = result[(result.LastIndexOf('\\') + 1)..];
#else
            fileName = result[(result.LastIndexOf('/') + 1)..];
#endif

            var newName = string.Join(string.Empty, fileName.Split(Path.GetInvalidFileNameChars()));
            return result[..^fileName.Length] + newName;
        }

        public static void CopyDirectory(string sourceDir, string targetDir)
        {
            if (!Directory.Exists(targetDir))
                Directory.CreateDirectory(targetDir);

            foreach (var filePath in Directory.GetFiles(sourceDir).Where(file => !file.EndsWith(MetaExtension)))
                File.Copy(filePath, Path.Combine(targetDir, Path.GetFileName(filePath)));

            foreach (var directory in Directory.GetDirectories(sourceDir).Where(dir => !string.IsNullOrEmpty(dir)))
                CopyDirectory(directory, Path.Combine(targetDir, Path.GetFileName(directory)));
        }

#if ENABLE_WINMD_SUPPORT
        public static async System.Threading.Tasks.Task<string> CacheFileAsync(string sourceFilePath)
        {
            Windows.Storage.StorageFile sourceStorageFile = UwpFileBrowser.LastOpenFile;
            // Picked files need not have a filesystem path, so prefer the picked file's own name.
            string fileName = sourceStorageFile?.Name ?? Path.GetFileName(sourceFilePath);
            Windows.Storage.StorageFolder cacheStorageFolder = Windows.Storage.ApplicationData.Current.LocalCacheFolder;
            var cacheStorageFile = await sourceStorageFile.CopyAsync(
                cacheStorageFolder, fileName,  Windows.Storage.NameCollisionOption.ReplaceExisting);
            string cacheFilePath = cacheStorageFile.Path;
            return cacheFilePath;
        }
#elif UNITY_ANDROID || UNITY_IOS
        public static string CacheFile(string sourceFilePath, string fileName)
        {
            var cacheFilePath = Application.temporaryCachePath + "/" + GetSafeFileName(fileName);
            var texture2D = NativeGallery.LoadImageAtPath(sourceFilePath, -1, false);
            try
            {
                File.WriteAllBytes(cacheFilePath, texture2D.EncodeToPNG());
            }
            finally
            {
                // NativeGallery leaves the loaded texture to the caller.
                if (texture2D != null)
                    UnityEngine.Object.Destroy(texture2D);
            }

            return cacheFilePath;
        }
#else
        public static string CacheFile(string sourceFilePath)
        {
            var fileName = Path.GetFileName(sourceFilePath);
#if UNITY_WEBGL && !UNITY_EDITOR
            // Different image pickers can select identically named files before the game is saved.
            fileName = Guid.NewGuid().ToString("N") + "-" + fileName;
#endif
            var cacheFilePath =
                Path.Combine(Application.temporaryCachePath, fileName ?? throw new FileNotFoundException());
            File.Copy(sourceFilePath, cacheFilePath, true);
            return cacheFilePath;
        }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Lists the top-level StreamingAssets folders in the APK that contain <paramref name="requiredFileName"/>.</summary>
        public static List<string> ListAndroidStreamingAssetsDirectories(string requiredFileName)
        {
            var directories = new List<string>();
            using var zipFile = new ZipFile(File.OpenRead(Application.dataPath)) { IsStreamOwner = true };
            foreach (ZipEntry zipEntry in zipFile)
            {
                var name = zipEntry.Name;
                if (!zipEntry.IsFile || !name.StartsWith(AndroidStreamingAssetsDirectory) ||
                    name.StartsWith(AndroidStreamingAssetsInternalDataDirectory))
                    continue;
                var relativePath = name[AndroidStreamingAssetsDirectory.Length..];
                var separator = relativePath.IndexOf('/');
                if (separator > 0 && relativePath[(separator + 1)..] == requiredFileName)
                    directories.Add(relativePath[..separator]);
            }

            return directories;
        }

        /// <summary>Extracts the StreamingAssets folder <paramref name="directoryName"/> from the APK.</summary>
        public static void ExtractAndroidStreamingAssetsDirectory(string directoryName, string targetPath)
        {
            var prefix = AndroidStreamingAssetsDirectory + directoryName + DirectorySeparator;
            Directory.CreateDirectory(targetPath);
            var createdDirectories = new HashSet<string>();
            var buffer = new byte[81920];
            using var zipFile = new ZipFile(File.OpenRead(Application.dataPath)) { IsStreamOwner = true };
            foreach (ZipEntry zipEntry in zipFile)
            {
                if (!zipEntry.IsFile || !zipEntry.Name.StartsWith(prefix) || zipEntry.Name.EndsWith(MetaExtension))
                    continue;

                var relativePath = zipEntry.Name[prefix.Length..];
                var filePath = Path.Combine(targetPath, relativePath);
                var directory = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directory) && createdDirectories.Add(directory))
                    Directory.CreateDirectory(directory);

                using var zipStream = zipFile.GetInputStream(zipEntry);
                using var fileStream = File.Create(filePath);
                StreamUtils.Copy(zipStream, fileStream, buffer);
            }
        }
#endif

        public static void CreateZip(string sourceDirectory, string targetDirectory, string zipFileName)
        {
            if (!Directory.Exists(sourceDirectory))
                return;

            if (!Directory.Exists(targetDirectory))
                Directory.CreateDirectory(targetDirectory);

            var zipFilePath = Path.Combine(targetDirectory, zipFileName);
            var fastZip = new FastZip
            {
                CreateEmptyDirectories = true
            };
            fastZip.CreateZip(zipFilePath, sourceDirectory, true, null);
        }

        public static void ExtractZip(string zipPath, string targetDirectory)
        {
            if (!File.Exists(zipPath))
                return;

            if (!Directory.Exists(targetDirectory))
                Directory.CreateDirectory(targetDirectory);

            var fastZip = new FastZip();
            fastZip.ExtractZip(zipPath, targetDirectory, null);
        }

        public static void UnwrapFile(string filePath)
        {
            if (!File.Exists(filePath))
                return;

            var fileContents = File.ReadAllText(filePath);
            var unwrappedContent = string.Concat(fileContents.Skip(1).Take(fileContents.Length - 2));
            File.WriteAllText(filePath, unwrappedContent);
        }

        public static IEnumerator SaveUrlToFile(string url, string filePath, string postJsonBody = null,
            Dictionary<string, string> headers = null, Action<FileDownloadResult> completed = null)
        {
            if (string.IsNullOrEmpty(url) || !Uri.IsWellFormedUriString(url, UriKind.Absolute))
            {
                Debug.LogWarning("SaveUrlToFile::UrlInvalid:" + url + "," + filePath);
                yield break;
            }

            var directory = Path.GetDirectoryName(filePath);
            var fileName = Path.GetFileName(filePath);
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
            {
                Debug.LogWarning("SaveUrlToFile::FilepathInvalid:" + url + "," + filePath);
                yield break;
            }

#if UNITY_WEBGL
            if (url.StartsWith(HttpsPrefix))
            {
                url = ToCgsGamesProxyUrl(url);
                Debug.Log("CGS Games WebGL url : " + url);
            }
#else
            if (url.StartsWith(CgsGamesProxyPrefix))
                url = ToCgsGamesProxyUrl(url);
#endif

            var uriBuilder = url.StartsWith("http")
                ? new UriBuilder(url)
                {
                    Scheme = Uri.UriSchemeHttps, // enforce https over http
                    Port = -1 // default port for scheme
                }
                : new UriBuilder(url);
            var uri = uriBuilder.Uri;

            // Browser-selected files live in Unity's virtual filesystem, not at an HTTP URL.
            if (uri.IsFile)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    if (Path.GetFullPath(uri.LocalPath) != Path.GetFullPath(filePath))
                        File.Copy(uri.LocalPath, filePath, true);
                    completed?.Invoke(new FileDownloadResult(true, null, false));
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("SaveUrlToFile::LocalCopyFailed:" + exception.Message);
                }
                yield break;
            }

            var unityWebRequest = CreateUnityWebRequest(uri, postJsonBody, headers);
            var usedProxy = uri.AbsoluteUri.StartsWith(CgsGamesProxyPrefix, StringComparison.Ordinal);

            var success = false;
            for (var retryCount = 0; retryCount < MaxRetries && !success; retryCount++)
            {
                yield return unityWebRequest.SendWebRequest();

                if (unityWebRequest.result != UnityWebRequest.Result.Success
                    || !string.IsNullOrEmpty(unityWebRequest.error))
                {
                    Debug.LogWarning(
                        $"SaveUrlToFile::Failure {retryCount} got {unityWebRequest.responseCode} for {unityWebRequest.uri} with error: {unityWebRequest.error}");
                    yield return new WaitForSeconds(1 + retryCount); // wait before retry
                    unityWebRequest.Dispose();
                    unityWebRequest = CreateUnityWebRequest(uri, postJsonBody, headers);
                }
                else
                    success = true;
            }

            if (!success && postJsonBody == null && headers == null && uri.Scheme == Uri.UriSchemeHttps
                && !uri.AbsoluteUri.StartsWith(CgsGamesProxyPrefix))
            {
                var proxyUri = new Uri(ToCgsGamesProxyUrl(uri.AbsoluteUri));
                usedProxy = true;
                Debug.Log("SaveUrlToFile::ProxyFallback:" + proxyUri);
                unityWebRequest.Dispose();
                unityWebRequest = CreateUnityWebRequest(proxyUri, null, null);
                yield return unityWebRequest.SendWebRequest();
                success = unityWebRequest.result == UnityWebRequest.Result.Success
                          && string.IsNullOrEmpty(unityWebRequest.error);
                if (!success)
                    Debug.LogWarning(
                        $"SaveUrlToFile::ProxyFallbackFailed got {unityWebRequest.responseCode} for {proxyUri} with error: {unityWebRequest.error}");
            }

            if (!success)
            {
                Debug.LogWarning("SaveUrlToFile::All retries failed for: " + url);
                unityWebRequest.Dispose();
                yield break;
            }

            if (headers != null)
                foreach (var responseHeader in unityWebRequest.GetResponseHeaders())
                    headers.Add(responseHeader.Key, responseHeader.Value);

            var installed = false;
            try
            {
                if (!Directory.Exists(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllBytes(directory + DirectorySeparator + fileName, unityWebRequest.downloadHandler.data);
                installed = true;
            }
            catch (Exception error)
            {
                if (completed == null)
                {
                    unityWebRequest.Dispose();
                    throw;
                }
                Debug.LogWarning("SaveUrlToFile::WriteFailed:" + error.Message);
            }
            // url follows native redirects. A proxy response identifies the transport,
            // not the upstream document; never infer its origin from the requested URL.
            var downloaded = FileDownloadResult.FromResponse(unityWebRequest.url,
                usedProxy ||
                unityWebRequest.url.StartsWith(CgsGamesProxyPrefix, StringComparison.Ordinal),
                unityWebRequest.GetResponseHeader(FileDownloadResult.FinalUrlHeader));
            unityWebRequest.Dispose();
            completed?.Invoke(installed ? downloaded : new FileDownloadResult(false, null, true));
        }

        private static UnityWebRequest CreateUnityWebRequest(Uri uri, string postJsonBody = null,
            Dictionary<string, string> headers = null)
        {
            var unityWebRequest =
                (postJsonBody == null ? UnityWebRequest.Get(uri) : new UnityWebRequest(uri, "POST"));
            if (postJsonBody != null)
            {
                var bytes = Encoding.UTF8.GetBytes(postJsonBody);
                unityWebRequest.uploadHandler = new UploadHandlerRaw(bytes);
                unityWebRequest.downloadHandler = new DownloadHandlerBuffer();
                unityWebRequest.SetRequestHeader("Content-Type", "application/json");
            }

            if (headers == null)
                return unityWebRequest;

            foreach (var header in headers)
                unityWebRequest.SetRequestHeader(header.Key, header.Value);
            return unityWebRequest;
        }

        public static IEnumerator RunOutputCoroutine<T>(IEnumerator coroutine, Action<T> output) where T : class
        {
            if (coroutine == null || output == null)
            {
                Debug.LogWarning("RunOutputCoroutine::ParamsInvalid:" + coroutine + "," + output);
                yield break;
            }

            object result = null;
            while (coroutine.MoveNext())
            {
                result = coroutine.Current;
                yield return result;
            }

            output(result as T);
        }

        // Note: Memory Leak Potential
        // Reads the image file directly from disk rather than through a file:// UnityWebRequest,
        // which url-decodes '+' in the path to a space and fails for paths containing '+'
        public static IEnumerator CreateAndOutputSpriteFromImageFile(string imageFilePath, string backUpImageUrl)
        {
            if (!File.Exists(imageFilePath))
                yield return SaveUrlToFile(backUpImageUrl, imageFilePath);

            if (!File.Exists(imageFilePath))
            {
                Debug.LogWarning("CreateAndOutputSpriteFromImageFile::TextureFileMissing:" + imageFilePath);
                yield return null;
                yield break;
            }

            byte[] bytes;
#if UNITY_WEBGL
            try
            {
                bytes = File.ReadAllBytes(imageFilePath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("CreateAndOutputSpriteFromImageFile::ReadFailed:" + ex);
                bytes = null;
            }

            if (bytes == null)
            {
                yield return null;
                yield break;
            }
#else
            var loadTask = Task.Run(() => File.ReadAllBytes(imageFilePath));
            while (!loadTask.IsCompleted)
                yield return null;
            if (loadTask.IsFaulted)
            {
                Debug.LogWarning("CreateAndOutputSpriteFromImageFile::ReadFailed:" + loadTask.Exception);
                yield return null;
                yield break;
            }

            bytes = loadTask.Result;
#endif

            if (bytes is not { Length: > 0 })
            {
                Debug.LogWarning("CreateAndOutputSpriteFromImageFile::TextureFileEmpty:" + imageFilePath);
                try
                {
                    File.Delete(imageFilePath);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("CreateAndOutputSpriteFromImageFile::DeleteFailed:" + ex);
                }

                yield return null;
                yield break;
            }

            var texture = IsWebp(bytes) ? DecodeWebp(bytes) : CreateTexture2D(bytes);
            if (texture == null)
            {
                // An undecodable cached file is likely a bad download (e.g. an error page),
                // so delete it to allow re-downloading it on the next attempt
                Debug.LogWarning("CreateAndOutputSpriteFromImageFile::UndecodableFileDeleted:" + imageFilePath);
                try
                {
                    File.Delete(imageFilePath);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("CreateAndOutputSpriteFromImageFile::DeleteFailed:" + ex);
                }
                yield return null;
                yield break;
            }

            yield return CreateSprite(texture);
        }

        // Note: Memory Leak Potential
        public static IEnumerator CreateAndOutputSpriteFromImageFile(string imageUrl)
        {
            var uri = new Uri(imageUrl);
            if (uri.IsFile)
            {
                yield return CreateSprite(uri.LocalPath);
                yield break;
            }

            using var unityWebRequest = CreateUnityWebRequest(uri);
            yield return unityWebRequest.SendWebRequest();
            if (unityWebRequest.result != UnityWebRequest.Result.Success ||
                !string.IsNullOrEmpty(unityWebRequest.error))
            {
                Debug.LogWarning("CreateAndOutputSpriteFromImageFile::unityWebRequest.Error:"
                                 + unityWebRequest.error + " " + unityWebRequest.url);
                yield return null;
            }
            else
            {
                var bytes = unityWebRequest.downloadHandler.data;
                if (bytes is not { Length: > 0 })
                {
                    Debug.LogWarning("CreateAndOutputSpriteFromImageFile::TextureFileEmpty:" + unityWebRequest.url);
                    yield return null;
                }

                var texture = IsWebp(bytes) ? DecodeWebp(bytes) : CreateTexture2D(bytes);
                yield return CreateSprite(texture);
            }
        }

        // Note: Memory Leak Potential
        public static Sprite CreateSprite(string textureFilePath)
        {
            if (!File.Exists(textureFilePath))
            {
                Debug.LogWarning("CreateSprite::TextureFileMissing");
                return null;
            }

            var bytes = File.ReadAllBytes(textureFilePath);
            if (bytes is not { Length: > 0 })
            {
                Debug.LogWarning("CreateSprite::TextureFileEmpty:" + textureFilePath);
                return null;
            }

            var texture = IsWebp(bytes) ? DecodeWebp(bytes) : CreateTexture2D(bytes);
            return CreateSprite(texture);
        }

        // Note: Memory Leak Potential
        public static Sprite CreateSprite(byte[] bytes)
        {
            if (bytes is not { Length: > 0 })
                return null;

            try
            {
                return CreateSprite(IsWebp(bytes) ? DecodeWebp(bytes) : CreateTexture2D(bytes));
            }
            catch (Exception exception)
            {
                Debug.LogWarning(ImageDecodeErrorMessage + exception.Message);
                return null;
            }
        }

        private static Sprite CreateSprite(Texture2D texture)
        {
            if (texture != null)
                return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            Debug.LogWarning("CreateSprite::TextureNull");
            return null;
        }

        public static IEnumerator CreateSpriteFromFileAsync(string textureFilePath, Action<Sprite> output,
            Action onInvalidImage = null)
        {
            if (output == null)
            {
                Debug.LogWarning("CreateSpriteFromFileAsync::OutputNull");
                yield break;
            }

            if (!File.Exists(textureFilePath))
            {
                Debug.LogWarning("CreateSpriteFromFileAsync::TextureFileMissing");
                output(null);
                yield break;
            }

            yield return ReadImageFileBytes(textureFilePath, bytes =>
            {
                if (bytes == null)
                {
                    output(null);
                    return;
                }

                if (bytes.Length == 0)
                {
                    Debug.LogWarning("CreateSpriteFromFileAsync::TextureFileEmpty:" + textureFilePath);
                    onInvalidImage?.Invoke();
                    output(null);
                    return;
                }

                var sprite = CreateSprite(bytes);
                if (sprite == null)
                    onInvalidImage?.Invoke();
                output(sprite);
            });
        }

        public static IEnumerator ReadImageFileBytes(string path, Action<byte[]> output)
        {
            if (output == null)
                yield break;
#if UNITY_WEBGL
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(ImageReadErrorMessage + path + " " + exception.Message);
                output(null);
                yield break;
            }
            output(bytes);
#else
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var cancellationToken = cancellation.Token;
            var loadTask = Task.Run(() => ReadImageFileAsync(path, cancellationToken), cancellationToken);
            // Observe faults even if the caller leaves the page before the read finishes.
            _ = loadTask.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            try
            {
                while (!loadTask.IsCompleted && !cancellation.IsCancellationRequested)
                    yield return null;
                if (loadTask.Status == TaskStatus.RanToCompletion)
                    output(loadTask.Result);
                else
                {
                    Debug.LogWarning(ImageReadErrorMessage + path + " " +
                                     (loadTask.Exception?.Message ?? "Read cancelled or timed out."));
                    output(null);
                }
            }
            finally
            {
                // Leaving a page also cancels reads waiting for a physical I/O slot.
                cancellation.Cancel();
            }
#endif
        }

#if !UNITY_WEBGL
        private static async Task<byte[]> ReadImageFileAsync(string path, CancellationToken cancellationToken)
        {
            await ImageFileReads.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                ImageFileReads.Release();
            }
        }
#endif

        // Some hosts serve webp bytes under a .jpg/.png url with a mismatched Content-Type,
        // so the file signature is checked instead of trusting the file extension
        public static bool IsWebp(byte[] bytes)
        {
            return bytes is { Length: >= 12 } && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' &&
                   bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P';
        }

        public static bool IsWebpFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            try
            {
                using var fileStream = File.OpenRead(filePath);
                var header = new byte[12];
                var offset = 0;
                while (offset < header.Length)
                {
                    var read = fileStream.Read(header, offset, header.Length - offset);
                    if (read <= 0)
                        break;
                    offset += read;
                }

                return offset == header.Length && IsWebp(header);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("IsWebpFile::ReadFailed:" + filePath + " " + ex);
                return false;
            }
        }

        // Can return null
        private static Texture2D DecodeWebp(byte[] bytes)
        {
            var textures = WebPDecoderWrapper.Decode(bytes).Result;
            return textures?.FirstOrDefault().Item1;
        }

        // Textures from DecodeWebp() are gpu-only, so this is for when the pixel data must be accessible from scripts
        // Can return null
        public static Texture2D DecodeWebpReadable(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return null;

            var texture = WebP.Texture2DExt.CreateTexture2DFromWebP(bytes, lMipmaps: false, lLinear: false,
                out var error, makeNoLongerReadable: false);
            if (error == WebP.Error.Success && texture != null)
                return texture;

            if (texture != null)
                UnityEngine.Object.Destroy(texture);

            // The static decoder cannot decode animated webp, so fall back to the animation decoder
            // and copy its gpu-only texture into a readable one
            var animatedTexture = DecodeWebp(bytes);
            if (animatedTexture == null)
                return null;

            var renderTexture = RenderTexture.GetTemporary(animatedTexture.width, animatedTexture.height, 0);
            var previousActive = RenderTexture.active;
            try
            {
                Graphics.Blit(animatedTexture, renderTexture);
                RenderTexture.active = renderTexture;
                var readableTexture =
                    new Texture2D(animatedTexture.width, animatedTexture.height, TextureFormat.RGBA32, false);
                readableTexture.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
                readableTexture.Apply();
                return readableTexture;
            }
            finally
            {
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(renderTexture);
                UnityEngine.Object.Destroy(animatedTexture);
            }
        }

        // Can return null
        private static Texture2D CreateTexture2D(byte[] bytes)
        {
            var texture2D = new Texture2D(2, 2);
            var didLoad = texture2D.LoadImage(bytes);
            if (didLoad)
                return texture2D;
            UnityEngine.Object.Destroy(texture2D);
            return null;
        }

        // Requires a readable texture; the caller is responsible for destroying the original texture
        public static Texture2D Rotate90Clockwise(Texture2D texture)
        {
            var width = texture.width;
            var height = texture.height;
            var rotatedWidth = height;
            var rotatedHeight = width;
            var pixels = texture.GetPixels32();
            var rotatedPixels = new Color32[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                    rotatedPixels[(width - 1 - x) * rotatedWidth + y] = pixels[row + x];
            }

            var rotatedTexture = new Texture2D(rotatedWidth, rotatedHeight, TextureFormat.RGBA32, false);
            rotatedTexture.SetPixels32(rotatedPixels);
            rotatedTexture.Apply();
            return rotatedTexture;
        }
    }
}
