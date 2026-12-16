using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MonitorKontrol.Services
{
    /// <summary>
    /// Bir ekranı Windows masaüstünden geçici olarak çıkarır (görüntü sinyali kesilir, monitör kendi uykusuna geçer)
    /// ve sonra aynı konum/çözünürlükle geri ekler. Değişiklik Windows'a kalıcı kaydedilmez:
    /// yeniden başlatınca veya Win+P ile her şey eski haline döner.
    /// (C# 5 uyumlu yazıldı; PowerShell Add-Type ile ayrıca denenebilsin diye.)
    /// </summary>
    public static class DisplayDetach
    {
        [StructLayout(LayoutKind.Sequential)] public struct LUID { public uint Low; public int High; }

        [StructLayout(LayoutKind.Sequential)]
        public struct PATH_SOURCE { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct PATH_TARGET
        {
            public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation;
            public uint scaling; public uint refreshNum; public uint refreshDen; public uint scanLineOrdering; public int targetAvailable; public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PATH_INFO { public PATH_SOURCE sourceInfo; public PATH_TARGET targetInfo; public uint flags; }

        // DISPLAYCONFIG_MODE_INFO: 64 bayt (infoType, id, adapterId + 48 baytlık birleşik alan)
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        public struct MODE_INFO
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
            // kaynak modu (infoType=1): genişlik, yükseklik, piksel biçimi, konum
            [FieldOffset(16)] public uint srcWidth;
            [FieldOffset(20)] public uint srcHeight;
            [FieldOffset(24)] public uint srcPixelFormat;
            [FieldOffset(28)] public int srcX;
            [FieldOffset(32)] public int srcY;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SOURCE_DEVICE_NAME
        {
            public uint type; public uint size; public LUID adapterId; public uint id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
        }

        const uint QDC_ONLY_ACTIVE_PATHS = 2;
        const uint SDC_APPLY = 0x80, SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20, SDC_ALLOW_CHANGES = 0x400;
        const uint PATH_ACTIVE = 1;
        const uint MODE_SOURCE = 1, MODE_TARGET = 2;
        const uint INVALID_IDX = 0xFFFFFFFF;

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH_INFO[] paths, ref uint numModes, [Out] MODE_INFO[] modes, IntPtr topology);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint numPaths, PATH_INFO[] paths, uint numModes, MODE_INFO[] modes, uint flags);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_DEVICE_NAME req);
        [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int DisplayConfigGetTargetName(ref TARGET_DEVICE_NAME req);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

        // DISPLAYCONFIG_TARGET_DEVICE_NAME: monitörün aygıt yolu (model + bağlantı noktası, ör. \\?\DISPLAY#DELA199#...UID4353#{...})
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TARGET_DEVICE_NAME
        {
            public uint type; public uint size; public LUID adapterId; public uint id;
            public uint flags; public uint outputTechnology; public ushort edidManufactureId; public ushort edidProductCodeId; public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        /// <summary>
        /// Monitörün kalıcı kimliği (aygıt yolu). Windows'un \\.\DISPLAYn numaraları kablo/yer değişince veya ekran çıkarılıp
        /// eklenince başka monitöre kayabilir; bu yol ise monitörün modeline ve bağlandığı porta bağlıdır. Bulunamazsa "".
        /// </summary>
        public static string MonitorPathFor(string gdiDevice, uint index)
        {
            const uint EDD_GET_DEVICE_INTERFACE_NAME = 1;
            return ActiveMonitorId(gdiDevice, index, EDD_GET_DEVICE_INTERFACE_NAME);
        }

        /// <summary>Ekranın benzersiz monitör kimliği, ör. MONITOR\MNR2700\{...}\0003. Bulunamazsa "".</summary>
        public static string MonitorIdFor(string gdiDevice, uint index) { return ActiveMonitorId(gdiDevice, index, 0); }

        /// <summary>
        /// Ekranda (\\.\DISPLAYn) gerçekten görüntü veren index'inci monitörün kimliği. Windows her ekranın altında, masaüstünden
        /// çıkarılmış (kapatılmış) monitörleri de listeler, hem de çoğu zaman en başta. Onlar atlanmazsa açık monitörler kapalı
        /// olanın adını ve durumunu alır.
        /// </summary>
        static string ActiveMonitorId(string gdiDevice, uint index, uint flags)
        {
            const uint DISPLAY_DEVICE_ACTIVE = 1;
            uint active = 0;
            for (uint n = 0; ; n++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                if (!EnumDisplayDevices(gdiDevice, n, ref dd, 0)) return "";
                if ((dd.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0 || active++ != index) continue;
                if (flags != 0)
                {
                    dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                    if (!EnumDisplayDevices(gdiDevice, n, ref dd, flags)) return "";
                }
                return dd.DeviceID ?? "";
            }
        }

        static bool IsMonitorPath(string id) { return id != null && id.StartsWith(@"\\?\", StringComparison.Ordinal); }

        static string TargetPath(LUID adapter, uint targetId)
        {
            var req = new TARGET_DEVICE_NAME
            {
                type = 2, // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
                size = (uint)Marshal.SizeOf(typeof(TARGET_DEVICE_NAME)),
                adapterId = adapter,
                id = targetId,
            };
            return DisplayConfigGetTargetName(ref req) == 0 ? (req.monitorDevicePath ?? "") : "";
        }

        /// <summary>Kimliğe (monitör aygıt yolu ya da yedek olarak \\.\DISPLAYn adı) uyan etkin yolun sırası, yoksa -1.</summary>
        static int Find(PATH_INFO[] paths, string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            bool byPath = IsMonitorPath(id);
            for (int i = 0; i < paths.Length; i++)
            {
                string n = byPath ? TargetPath(paths[i].targetInfo.adapterId, paths[i].targetInfo.id) : SourceName(paths[i]);
                if (string.Equals(n, id, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        /// <summary>Monitör şu an masaüstünde (etkin) mi?</summary>
        public static bool IsActive(string id)
        {
            PATH_INFO[] paths; MODE_INFO[] modes;
            return Query(out paths, out modes) && Find(paths, id) >= 0;
        }

        /// <summary>Çıkarılmış ekranların kimlikleri.</summary>
        public static List<string> DetachedIds() { lock (L) return new List<string>(_saved.Keys); }

        /// <summary>Çıkarılan ekranın geri eklemek için gereken bilgileri.</summary>
        public sealed class Saved
        {
            public PATH_INFO Path;
            public MODE_INFO? SourceMode;
            public MODE_INFO? TargetMode;
        }

        static readonly object L = new object();
        static readonly Dictionary<string, Saved> _saved = new Dictionary<string, Saved>(StringComparer.OrdinalIgnoreCase);

        public static bool IsDetached(string id) { lock (L) return _saved.ContainsKey(id); }

        public static bool AnyDetached { get { lock (L) return _saved.Count > 0; } }

        /// <summary>Ekran başka yoldan (Win+P, Ekran ayarları) geri eklendiyse kayıtlı bilgiyi unut.</summary>
        public static void Forget(string id) { lock (L) _saved.Remove(id); }

        static bool Query(out PATH_INFO[] paths, out MODE_INFO[] modes)
        {
            paths = null; modes = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint np, nm;
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0) return false;
                var p = new PATH_INFO[np];
                var m = new MODE_INFO[nm];
                int r = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, p, ref nm, m, IntPtr.Zero);
                if (r == 122) continue; // ERROR_INSUFFICIENT_BUFFER: bu arada ekran değişti, tekrar dene
                if (r != 0) return false;
                Array.Resize(ref p, (int)np);
                Array.Resize(ref m, (int)nm);
                paths = p; modes = m;
                return true;
            }
            return false;
        }

        static string SourceName(PATH_INFO p)
        {
            var req = new SOURCE_DEVICE_NAME
            {
                type = 1, // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
                size = (uint)Marshal.SizeOf(typeof(SOURCE_DEVICE_NAME)),
                adapterId = p.sourceInfo.adapterId,
                id = p.sourceInfo.id,
            };
            return DisplayConfigGetDeviceInfo(ref req) == 0 ? req.viewGdiDeviceName : "";
        }

        /// <summary>Ekran (ör. \\.\DISPLAY3) masaüstünün ana ekranı mı?</summary>
        public static bool IsPrimary(string id)
        {
            PATH_INFO[] paths; MODE_INFO[] modes;
            if (!Query(out paths, out modes)) return false;
            int k = Find(paths, id);
            if (k < 0) return false;
            uint i = paths[k].sourceInfo.modeInfoIdx;
            return i < modes.Length && modes[i].infoType == MODE_SOURCE && modes[i].srcX == 0 && modes[i].srcY == 0;
        }

        /// <summary>Ekranı masaüstünden çıkarır. Sonuç: 0 başarılı, aksi halde Windows hata kodu (-1: ekran bulunamadı, -2: son ekran).</summary>
        public static int Detach(string id)
        {
            PATH_INFO[] paths; MODE_INFO[] modes;
            if (!Query(out paths, out modes)) return -3;
            int idx = Find(paths, id);
            if (idx < 0) return -1;
            if (paths.Length < 2) return -2;

            var path = paths[idx];
            var saved = new Saved { Path = path };
            if (path.sourceInfo.modeInfoIdx < modes.Length) saved.SourceMode = modes[path.sourceInfo.modeInfoIdx];
            if (path.targetInfo.modeInfoIdx < modes.Length) saved.TargetMode = modes[path.targetInfo.modeInfoIdx];

            var rest = new List<PATH_INFO>(paths);
            rest.RemoveAt(idx);
            int r = SetDisplayConfig((uint)rest.Count, rest.ToArray(), (uint)modes.Length, modes,
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES);
            if (r == 0) lock (L) _saved[id] = saved;
            return r;
        }

        const uint SDC_TOPOLOGY_EXTEND = 0x4;

        /// <summary>
        /// Win+P > "Genişlet" ile aynı: bağlı tüm ekranları Windows'un kayıtlı son düzeniyle masaüstüne ekler.
        /// Kayıtlı bilgi kaybolduysa (program kapandı) yedek yol.
        /// </summary>
        public static int ExtendAll()
        {
            int r = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            if (r == 0) lock (L) _saved.Clear();
            return r;
        }

        /// <summary>
        /// Çıkarılan ekranı eski konumu ve çözünürlüğüyle geri ekler. 0 başarılı; -4: kayıtlı bağlantı noktasında artık başka
        /// bir monitör var (kablolar değişmiş), yanlış monitörü açmamak için eklenmez.
        /// </summary>
        public static int Attach(string id)
        {
            Saved saved;
            lock (L) if (!_saved.TryGetValue(id, out saved)) return -1;
            if (IsMonitorPath(id) &&
                !string.Equals(TargetPath(saved.Path.targetInfo.adapterId, saved.Path.targetInfo.id), id, StringComparison.OrdinalIgnoreCase))
                return -4;
            PATH_INFO[] paths; MODE_INFO[] modes;
            if (!Query(out paths, out modes)) return -3;

            var modeList = new List<MODE_INFO>(modes);
            var path = saved.Path;
            path.flags |= PATH_ACTIVE;
            if (saved.SourceMode.HasValue) { path.sourceInfo.modeInfoIdx = (uint)modeList.Count; modeList.Add(saved.SourceMode.Value); }
            else path.sourceInfo.modeInfoIdx = INVALID_IDX;
            if (saved.TargetMode.HasValue) { path.targetInfo.modeInfoIdx = (uint)modeList.Count; modeList.Add(saved.TargetMode.Value); }
            else path.targetInfo.modeInfoIdx = INVALID_IDX;

            var pathList = new List<PATH_INFO>(paths);
            pathList.Add(path);
            int r = SetDisplayConfig((uint)pathList.Count, pathList.ToArray(), (uint)modeList.Count, modeList.ToArray(),
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES);
            if (r == 0) lock (L) _saved.Remove(id);
            return r;
        }
    }
}
