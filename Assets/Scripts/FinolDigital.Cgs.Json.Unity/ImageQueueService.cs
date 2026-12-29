/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Networking;
using UnityExtensionMethods;

namespace FinolDigital.Cgs.Json.Unity
{
    [NoAutoStaticsCleanup]
    public class ImageQueueService
    {
        public const string SizeWarningMessage = "WARNING: Card image for {0} ({1}) is too large! \n" +
                                                 "Recommended Action: Delete the Card, compress the image file using a tool like " +
                                                 "https://www.iloveimg.com/compress-image " +
                                                 ", then re-import.";

        public const int MaxImageFileSizeBytes = 2_000_000; // 2 MB
        private const int ConcurrentQueueSize = 5;
        private const int RequestTimeoutSeconds = 15;
        private const string LoadErrorMessage = "Failed to load card image: ";
        private const string CacheErrorMessage = "Failed to cache card image: ";

        public static ImageQueueService Instance { get; private set; } = new();

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = new ImageQueueService();
        }

        private readonly LinkedList<UnityCard> _queue = new();
        private readonly Dictionary<UnityCard, LinkedListNode<UnityCard>> _pending = new();
        private readonly HashSet<UnityCard> _active = new();

        public void Enqueue(UnityCard unityCard)
        {
            if (unityCard == null || _pending.ContainsKey(unityCard) || _active.Contains(unityCard))
                return;

            _pending.Add(unityCard, _queue.AddLast(unityCard));
        }

        public void CancelPending(UnityCard unityCard)
        {
            if (unityCard == null || !_pending.TryGetValue(unityCard, out var node))
                return;

            _queue.Remove(node);
            _pending.Remove(unityCard);
            unityCard.OnLoadImage(null);
        }

        public void ProcessQueue(MonoBehaviour coroutineRunner)
        {
            if (coroutineRunner == null || !coroutineRunner.isActiveAndEnabled)
                return;

            while (_active.Count < ConcurrentQueueSize && _queue.First != null)
            {
                var card = _queue.First.Value;
                _queue.RemoveFirst();
                _pending.Remove(card);
                if (!card.HasImageDisplays)
                {
                    card.OnLoadImage(null);
                    continue;
                }

                _active.Add(card);
                coroutineRunner.StartCoroutine(RunLoad(card));
            }
        }

        // Drive nested iterators ourselves so cancellation and exceptions always dispose requests
        // and release the slot, even when a nested file/decoder coroutine fails.
        private IEnumerator RunLoad(UnityCard card)
        {
            var iterators = new Stack<IEnumerator>();
            try
            {
                iterators.Push(LoadImageSprite(card));
                while (iterators.Count > 0 && card.HasImageDisplays)
                {
                    var iterator = iterators.Peek();
                    bool moved;
                    object current = null;
                    try
                    {
                        moved = iterator.MoveNext();
                        if (moved)
                            current = iterator.Current;
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning(LoadErrorMessage + card.Id + ": " + exception.Message);
                        yield break;
                    }

                    if (!moved)
                    {
                        iterators.Pop();
                        (iterator as IDisposable)?.Dispose();
                    }
                    else if (current is IEnumerator nested)
                        iterators.Push(nested);
                    else if (current is AsyncOperation operation)
                    {
                        while (!operation.isDone && card.HasImageDisplays)
                            yield return null;
                    }
                    else
                        yield return current;
                }
            }
            finally
            {
                while (iterators.Count > 0)
                {
                    try
                    {
                        (iterators.Pop() as IDisposable)?.Dispose();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning(LoadErrorMessage + card.Id + ": " + exception.Message);
                    }
                }

                _active.Remove(card);
                card.OnLoadImage(null);
                if (!card.HasImageDisplays)
                    card.ImageSprite = null;
            }
        }

        protected virtual IEnumerator LoadImageSprite(UnityCard card)
        {
            Sprite sprite = null;
            try
            {
                var hasSource = Uri.TryCreate(card.ImageWebUrl, UriKind.Absolute, out var uri);
                var path = card.ImageFilePath;
                if (File.Exists(path))
                {
                    // A local import may be the only copy. CacheImage replaces it only after a successful decode.
                    yield return UnityFileMethods.CreateSpriteFromFileAsync(path, value => sprite = value);
                    if (sprite != null)
                        yield break;
                }
                else if (!hasSource || (uri.IsFile && !File.Exists(uri.LocalPath)))
                {
                    // Older game edits could reset the configured extension without renaming imported PNGs.
                    var png = Path.ChangeExtension(path, "png");
                    if (!File.Exists(png))
                        png = Path.ChangeExtension(path, "PNG");
                    if (File.Exists(png))
                        yield return UnityFileMethods.CreateSpriteFromFileAsync(png, value => sprite = value);
                    yield break;
                }

                if (!hasSource)
                    yield break;

                if (uri.IsFile)
                {
                    // Browser imports live in the virtual filesystem, outside fetch's file: access.
                    yield return UnityFileMethods.ReadImageFileBytes(uri.LocalPath, bytes =>
                    {
                        sprite = UnityFileMethods.CreateSprite(bytes);
                        if (sprite != null)
                            CacheImage(card, bytes);
                    });
                    yield break;
                }

                if (uri.Scheme == Uri.UriSchemeHttp)
                    uri = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
                var url = uri.AbsoluteUri;
                var canProxy = uri.Scheme == Uri.UriSchemeHttps &&
                               !url.StartsWith(UnityFileMethods.CgsGamesProxyPrefix, StringComparison.Ordinal);
                for (var attempt = 0; attempt < (canProxy ? 2 : 1); attempt++)
                {
                    var requestUrl = attempt == 0 ? url : UnityFileMethods.ToCgsGamesProxyUrl(url);
                    using var request = CreateImageRequest(requestUrl);
                    request.timeout = RequestTimeoutSeconds;
                    try
                    {
                        yield return request.SendWebRequest();
                        if (request.result != UnityWebRequest.Result.Success)
                            continue;

                        var bytes = request.downloadHandler.data;
                        sprite = UnityFileMethods.CreateSprite(bytes);
                        if (sprite == null)
                            continue;

                        // Cache only decoded images, on both native and browser clients.
                        CacheImage(card, bytes);
                        yield break;
                    }
                    finally
                    {
                        if (!request.isDone)
                            request.Abort();
                    }
                }

                Debug.LogWarning(LoadErrorMessage + card.Id + " at " + url);
            }
            finally
            {
                card.OnLoadImage(sprite);
            }
        }

        protected virtual UnityWebRequest CreateImageRequest(string url) => UnityWebRequest.Get(url);

        private static void TryDeleteCacheFile(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(CacheErrorMessage + path + ": " + exception.Message);
            }
        }

        private static void CacheImage(UnityCard card, byte[] bytes)
        {
            if (bytes.Length > MaxImageFileSizeBytes)
                Debug.LogWarning(string.Format(SizeWarningMessage, card.Name, card.Id));
            var temporaryPath = card.ImageFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                // ReSharper disable once AssignNullToNotNullAttribute - Card images are always in a set directory
                Directory.CreateDirectory(Path.GetDirectoryName(card.ImageFilePath));
                File.WriteAllBytes(temporaryPath, bytes);
                if (File.Exists(card.ImageFilePath))
                    File.Replace(temporaryPath, card.ImageFilePath, null);
                else
                    File.Move(temporaryPath, card.ImageFilePath);
            }
            catch (Exception exception)
            {
                // A full or unavailable cache must not prevent displaying a downloaded image.
                Debug.LogWarning(CacheErrorMessage + card.Id + ": " + exception.Message);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    TryDeleteCacheFile(temporaryPath);
            }
        }
    }
}
