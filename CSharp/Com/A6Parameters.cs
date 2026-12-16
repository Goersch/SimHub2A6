using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimHub2SimRig.Shared;

namespace SimHub2SimRig.Com
{
    public sealed partial class Engine
    {
        volatile bool a6Setup;
        Guid a6SetupOwner;

        static bool IsA6Operation(string operation)
        {
            return operation == "a6.setup.open" || operation == "a6.setup.close" || operation == "a6.parameters.download";
        }

        Guid A6Session(Request request)
        {
            Guid session;
            if (!Guid.TryParse(request.HmiSession, out session)) throw new InvalidOperationException("A6 setup requires an HMI session");
            return session;
        }

        void OpenA6Setup(Request request)
        {
            Guid session = A6Session(request);
            if (busy || shutdown) throw new InvalidOperationException("An operation is already running");
            lock (MotionGate)
            {
                if (shutdown || busy || maintenance || analysis || Playback.State != "stopped") throw new InvalidOperationException("Close other dialogs first");
                if (a6Setup && a6SetupOwner != session)
                {
                    // A restarted HMI may recover an abandoned setup session.
                    // Keep motion blocked until the replacement dialog closes.
                    double last;
                    lock (hmiGate) if (hmiSessions.TryGetValue(a6SetupOwner, out last) && Timing.Now - last < 5) throw new InvalidOperationException("A6 setup is open");
                }
                if (!a6Setup && (connected || game)) throw new InvalidOperationException("SimHub is active");
                a6SetupOwner = session; a6Setup = true; armed = false;
                SetGame(false);
            }
        }

        void RequireA6Owner(Request request)
        {
            if (!a6Setup || a6SetupOwner != A6Session(request)) throw new InvalidOperationException("Open A6 setup first");
        }

        void CloseA6Setup(Request request)
        {
            lock (MotionGate)
            {
                if (!a6Setup) return;
                RequireA6Owner(request);
                a6Setup = false; a6SetupOwner = Guid.Empty;
                // Never replay cached positions; only a fresh packet can rearm.
                armed = false;
            }
        }

        Reply DownloadA6Parameters(Request request)
        {
            RequireA6Owner(request);
            if (request.Drive < 1 || request.Drive > 7 || !Config.Axes[request.Drive - 1].Enabled) throw new InvalidOperationException("Axes disabled");
            string path = Config.PathFor("INI/A6.json");
            string source = File.ReadAllText(path);
            var data = Json.Decode<A6SetupData>(source);
            if (data == null || data.MaxDrives != 7 || data.Parameters == null || data.ParameterCount != data.Parameters.Count) throw new InvalidDataException("Invalid A6 parameter catalogue");
            string group = request.ParameterGroup;
            if (group == null || (group != "ALL" && !data.Parameters.Keys.Any(key => key.StartsWith(group + ".", StringComparison.Ordinal)))) throw new InvalidOperationException("Invalid A6 parameter group");
            var selected = data.Parameters.Where(pair => group == "ALL" || pair.Key.StartsWith(group + ".", StringComparison.Ordinal)).OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
            if (selected.Length == 0 || selected.Any(pair => pair.Value == null || !new[] { "I16", "U16", "I32", "U32" }.Contains(pair.Value.DataType))) throw new InvalidDataException("Invalid A6 parameter catalogue");
            lock (jobGate)
            {
                if (busy || shutdown || Playback.State != "stopped") throw new InvalidOperationException("An operation is already running");
                busy = true; activity = "Parameter download"; error = "";
            }
            try
            {
                lock (MotionGate)
                {
                    RequireA6Owner(request);
                    if (!Bus.Connected) Bus.Connect(wireFactory);
                    // Word order belongs to the selected drive, not a previously
                    // read axis. Never use another axis's cached order here.
                    bool highFirst = (Bus.Read(request.Drive, 0x0a06)[0] & 1) != 0;
                    var values = new Dictionary<string, long>();
                    var unavailable = new Dictionary<string, ModbusException>();
                    foreach (var pair in selected)
                    {
                        if (Stop.IsSet || shutdown) throw new OperationCanceledException();
                        string type = pair.Value.DataType;
                        int address = int.Parse(pair.Key.Substring(1, 2) + pair.Key.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        int[] words;
                        try { words = Bus.Read(request.Drive, address, type.EndsWith("32", StringComparison.Ordinal) ? 2 : 1); }
                        catch (ModbusException failure)
                        {
                            // Only a valid illegal-address response from the
                            // requested drive makes this parameter unavailable.
                            // Transport failures and other device errors remain fatal.
                            if (failure.Code != 2 || failure.Function != 3 || failure.ResponseAxis != request.Drive || failure.RequestedAxis != request.Drive || failure.Address != address) throw;
                            unavailable.Add(pair.Key, failure); Log.Write(failure.Message); continue;
                        }
                        long value;
                        if (words.Length == 2)
                        {
                            uint bits = ((uint)words[highFirst ? 0 : 1] << 16) | (uint)words[highFirst ? 1 : 0];
                            value = type == "I32" ? (long)unchecked((int)bits) : bits;
                        }
                        else value = type == "I16" ? (long)unchecked((short)words[0]) : words[0];
                        values.Add(pair.Key, value);
                    }
                    if (Stop.IsSet || shutdown) throw new OperationCanceledException();
                    // Patch the original document so names, notes, provenance,
                    // defaults and every other drive/group remain intact.
                    var document = Json.Decode<Dictionary<string, object>>(source);
                    var parameters = (Dictionary<string, object>)document["parameters"];
                    string driveKey = request.Drive.ToString(CultureInfo.InvariantCulture);
                    foreach (var pair in values)
                    {
                        var parameter = (Dictionary<string, object>)parameters[pair.Key];
                        var actual = (Dictionary<string, object>)parameter["actualValues"];
                        actual[driveKey] = pair.Value;
                        object errorObject;
                        if (parameter.TryGetValue("readErrors", out errorObject) && errorObject is Dictionary<string, object>)
                        {
                            var readErrors = (Dictionary<string, object>)errorObject;
                            readErrors.Remove(driveKey);
                            if (readErrors.Count == 0) parameter.Remove("readErrors");
                        }
                    }
                    foreach (var pair in unavailable)
                    {
                        var parameter = (Dictionary<string, object>)parameters[pair.Key];
                        object errorObject;
                        if (!parameter.TryGetValue("readErrors", out errorObject) || !(errorObject is Dictionary<string, object>))
                            parameter["readErrors"] = errorObject = new Dictionary<string, object>();
                        ((Dictionary<string, object>)errorObject)[driveKey] = new Dictionary<string, object> {
                            { "exceptionCode", pair.Value.Code }, { "detail", pair.Value.Message }, { "attemptedAtUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) }
                        };
                    }
                    Json.Save(path, document);
                    return new Reply { Ok = true, Message = "finished", ParametersRead = values.Count, SkippedParameters = unavailable.Keys.ToArray() };
                }
            }
            finally { activity = ""; busy = false; }
        }
    }
}
