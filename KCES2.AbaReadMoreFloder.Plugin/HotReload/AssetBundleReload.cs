using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.ResourceProviders;
using WfSystem.Catalog;

namespace KCES2.AbaReadMoreFloder.Plugin.HotReload;

/// <summary>
/// 卸载已加载的资源包，并清掉 Addressables 的操作缓存，使下一次访问重新从磁盘读取。
/// Unloads a loaded asset bundle and clears the Addressables operation cache so the next access reads the file from disk again.
/// </summary>
internal static class AssetBundleReload
{
    /// <summary>
    /// AssetBundleResource 里持有真实 bundle 的私有字段，卸载后必须一并置空。
    /// The private field in AssetBundleResource holding the real bundle; it must be nulled after unloading.
    /// </summary>
    private static readonly FieldInfo assetBundleField =
        AccessTools.Field(typeof(AssetBundleResource), "m_AssetBundle");

    /// <summary>
    /// ResourceManager 里按路径索引的操作缓存，不清掉就会命中旧的 bundle 对象。
    /// The path-indexed operation cache in ResourceManager; leaving it alone makes the next lookup hit the old bundle.
    /// </summary>
    private static readonly FieldInfo operationCacheField =
        AccessTools.Field(typeof(ResourceManager), "m_AssetOperationCache");

    /// <summary>
    /// 缓存键里保存路径的公有字段，用于按路径定位要删除的缓存项。
    /// The public field on the cache key that stores the path, used to locate the entry to drop.
    /// </summary>
    private static FieldInfo cacheKeyIdField;

    /// <summary>
    /// 卸载一张目录表引用的全部资源包。失败只记录日志，不抛出，避免中断整轮重载。
    /// Unloads every archive referenced by one catalog. Failures are logged rather than thrown so the whole reload is never aborted.
    /// </summary>
    internal static void Unload(AssetBundleCatalog catalog, ManualLogSource logger)
    {
        var packs = catalog == null ? null : catalog.assetBundleResourcePacks;
        if (packs == null)
            return;

        foreach (var pack in packs)
        {
            if (pack == null || pack.location == null)
                continue;

            var path = pack.location.InternalId;
            try
            {
                UnloadBundle(pack, logger);
                DropCacheEntry(path, logger);
            }
            catch (Exception ex)
            {
                // 卸载失败时保留原状，最坏情况是这个包要等重启才更新。
                // A failed unload leaves things as they were; worst case this bundle waits for a restart.
                logger.LogWarning($"Could not unload '{path}': {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 用 Unload(false) 释放 bundle 的压缩数据但保留已实例化的对象，比游戏自带的 Unload(true) 温和。
    /// Releases the bundle's compressed data with Unload(false) while keeping instantiated objects, which is gentler than the game's own Unload(true).
    /// </summary>
    private static void UnloadBundle(AssetBundleCatalog.AssetBundleResourcePack pack, ManualLogSource logger)
    {
        var resource = pack.resource as AssetBundleResource;
        var bundle = resource == null || assetBundleField == null ? null : assetBundleField.GetValue(resource) as AssetBundle;
        if (bundle != null)
        {
            // false：只卸载压缩数据，已加载的模型与贴图继续留在内存里，避免角色身上出现丢失引用。
            // false: only the compressed data is dropped, so loaded models and textures stay alive and the character never holds a dangling reference.
            bundle.Unload(false);
            assetBundleField.SetValue(resource, null);
        }

        // 置空后 pack 不再声称自己持有资源，重建时会重新填充。
        // Nulling it stops the pack from claiming a resource; a rebuild fills it again.
        pack.resource = null;
    }

    /// <summary>
    /// 从 Addressables 的操作缓存里移除指定路径的条目，使下次访问重新创建加载操作。
    /// Removes the entry for the given path from the Addressables operation cache so the next access creates a fresh load operation.
    /// </summary>
    private static void DropCacheEntry(string path, ManualLogSource logger)
    {
        var manager = Addressables.ResourceManager;
        if (manager == null || operationCacheField == null)
        {
            logger.LogDebug("Operation cache is unavailable; the bundle may stay cached until a restart.");
            return;
        }

        if (!(operationCacheField.GetValue(manager) is IDictionary cache))
            return;

        var doomed = new List<object>();
        foreach (DictionaryEntry entry in cache)
        {
            var key = entry.Key;
            if (key == null)
                continue;

            // 键的实际类型是 internal 的 IdCacheKey，只能在运行时按名字取它的路径字段。
            // The key is the internal IdCacheKey, so its path field is only reachable by name at runtime.
            if (cacheKeyIdField == null || cacheKeyIdField.DeclaringType != key.GetType())
                cacheKeyIdField = AccessTools.Field(key.GetType(), "ID");

            if (cacheKeyIdField == null)
                return;

            if (string.Equals(cacheKeyIdField.GetValue(key) as string, path, StringComparison.OrdinalIgnoreCase))
                doomed.Add(key);
        }

        foreach (var key in doomed)
            cache.Remove(key);
    }
}