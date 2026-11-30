// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    internal sealed class HDRPLegacyPatchWarning
    {
        readonly int _identifier;
        readonly string _message;
        readonly EditorApplication.CallbackFunction _check;
        Action _logError;
        Action _removeError;
        bool _reported;
        double _nextCheckTime;

        internal HDRPLegacyPatchWarning(int identifier, string message, EditorApplication.CallbackFunction check)
        {
            _identifier = identifier;
            _message = message;
            _check = check;
        }

        internal void Initialize()
        {
            ConfigureStickyError();
            Clear();
            EditorApplication.projectChanged -= QueueCheck;
            EditorApplication.projectChanged += QueueCheck;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update -= Update;
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload -= Clear;
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting -= Clear;
            EditorApplication.quitting += Clear;
            QueueCheck();
        }

        internal bool Report(bool legacy)
        {
            if (!legacy)
            {
                if (_reported) Clear();
                return false;
            }
            if (!_reported)
            {
                _removeError?.Invoke();
                if (_logError != null) _logError();
                else Debug.LogError(_message);
                _reported = true;
            }
            return true;
        }

        void Clear()
        {
            _removeError?.Invoke();
            _reported = false;
        }

        void QueueCheck()
        {
            EditorApplication.delayCall -= _check;
            EditorApplication.delayCall += _check;
        }

        void OnPlayModeStateChanged(PlayModeStateChange state) => QueueCheck();

        void Update()
        {
            if (!_reported || EditorApplication.timeSinceStartup < _nextCheckTime
                || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            _nextCheckTime = EditorApplication.timeSinceStartup + 1;
            _check();
        }

        void ConfigureStickyError()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var log = typeof(Debug).GetMethod("LogSticky", flags);
            if (log == null) return;
            var identifierType = log.GetParameters()[0].ParameterType;
            var remove = typeof(Debug).GetMethod("RemoveLogEntriesByEntityId", flags, null,
                new[] { identifierType }, null)
                ?? typeof(Debug).GetMethod("RemoveLogEntriesByIdentifier", flags, null,
                    new[] { typeof(int) }, null);
            if (remove == null) return;

            object logIdentifier = _identifier;
            object removeIdentifier = _identifier;
            if (identifierType != typeof(int))
            {
                const BindingFlags factoryFlags = BindingFlags.Public | BindingFlags.Static;
                bool removeByEntityId = remove.GetParameters()[0].ParameterType == identifierType;
                var factory = identifierType.GetMethod(removeByEntityId ? "FromULong" : "op_Implicit",
                    factoryFlags, null, new[] { removeByEntityId ? typeof(ulong) : typeof(int) }, null);
                if (factory == null) return;
                object value = removeByEntityId ? (object)(ulong)_identifier : _identifier;
                logIdentifier = factory.Invoke(null, new[] { value });
                if (removeByEntityId) removeIdentifier = logIdentifier;
            }

            _logError = () => log.Invoke(null,
                new[] { logIdentifier, LogType.Error, LogOption.NoStacktrace, _message, null });
            _removeError = () => remove.Invoke(null, new[] { removeIdentifier });
        }

    }
}
