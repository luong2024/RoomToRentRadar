using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Maui.Storage;

namespace RoomToRentRadar.Services;

public record RoomReportEntry(
    string RoomId,
    string RoomTitle,
    string Reason,
    string Details,
    string HotlinePhone,
    string SubmittedAt);

public static class RoomPersistenceService
{
    private const string SavedRoomIdsKey = "RoomToRentRadar_Permanent_SavedRoomIds_v1";
    private const string ViewedRoomIdsKey = "RoomToRentRadar_Permanent_ViewedRoomIds_v1";
    private const string ReportsKey = "RoomToRentRadar_Permanent_Reports_v1";

    public static event Action? PersistenceChanged;

    public static HashSet<string> GetSavedRoomIds() => ReadIdSet(SavedRoomIdsKey);

    public static HashSet<string> GetViewedRoomIds() => ReadIdSet(ViewedRoomIdsKey);

    public static bool IsSaved(string roomId) => GetSavedRoomIds().Contains(roomId);

    public static bool IsViewed(string roomId) => GetViewedRoomIds().Contains(roomId);

    public static bool ToggleSaved(string roomId)
    {
        var set = GetSavedRoomIds();
        bool nowSaved;
        if (set.Contains(roomId))
        {
            set.Remove(roomId);
            nowSaved = false;
        }
        else
        {
            set.Add(roomId);
            nowSaved = true;
        }

        WriteIdSet(SavedRoomIdsKey, set);
        PersistenceChanged?.Invoke();
        return nowSaved;
    }

    public static void RemoveSavedRoom(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            return;

        var set = GetSavedRoomIds();
        if (set.Remove(roomId))
        {
            WriteIdSet(SavedRoomIdsKey, set);
            PersistenceChanged?.Invoke();
        }
    }

    public static void ClearAllSavedRooms()
    {
        WriteIdSet(SavedRoomIdsKey, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        PersistenceChanged?.Invoke();
    }

    public static void MarkAsViewed(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            return;

        var set = GetViewedRoomIds();
        if (set.Add(roomId))
        {
            WriteIdSet(ViewedRoomIdsKey, set);
            PersistenceChanged?.Invoke();
        }
    }

    public static void ClearViewedRooms()
    {
        WriteIdSet(ViewedRoomIdsKey, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        PersistenceChanged?.Invoke();
    }

    public static List<RoomReportEntry> GetReports()
    {
        try
        {
            var json = Preferences.Default.Get(ReportsKey, string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return new List<RoomReportEntry>();

            return JsonSerializer.Deserialize<List<RoomReportEntry>>(json) ?? new List<RoomReportEntry>();
        }
        catch
        {
            return new List<RoomReportEntry>();
        }
    }

    public static void AddReport(RoomReportEntry entry)
    {
        var list = GetReports();
        list.Insert(0, entry);
        var json = JsonSerializer.Serialize(list);
        Preferences.Default.Set(ReportsKey, json);
        PersistenceChanged?.Invoke();
    }

    public static void ClearReports()
    {
        Preferences.Default.Set(ReportsKey, JsonSerializer.Serialize(new List<RoomReportEntry>()));
        PersistenceChanged?.Invoke();
    }

    private static HashSet<string> ReadIdSet(string key)
    {
        try
        {
            var json = Preferences.Default.Get(key, string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var items = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            return new HashSet<string>(items, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void WriteIdSet(string key, HashSet<string> values)
    {
        var json = JsonSerializer.Serialize(values.ToList());
        Preferences.Default.Set(key, json);
    }
}
