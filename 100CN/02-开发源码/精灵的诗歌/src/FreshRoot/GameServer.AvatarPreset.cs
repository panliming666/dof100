#nullable enable
using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal const long PresetVoucher=490704493;
    internal const int InitialPresets=2, MaximumPresets=6;
    private const string PresetSlots="avatar_preset_slots", PresetCooldown="avatar_preset_ready_ms";

    internal static int AvatarPresetSlots(CharRow row) =>
        JsonNode.Parse(row.StateJson)?[PresetSlots] is JsonValue n && n.TryGetValue<int>(out int count)
            ? Math.Clamp(count,InitialPresets,MaximumPresets) : InitialPresets;

    internal CharRow? ExpandAvatarPreset(CharRow row,ushort slot,long now,out string reason)
    {
        reason="装扮预设扩展失败，请检查扩展券及物品锁。";
        if(row.Level<1 || !AllowedBagPosition(row,PresetVoucher,slot))return null;
        var root=PrepareBagRemoval(row,[(0u,slot,PresetVoucher,1L)],out var bag);
        if(root==null)return null;
        int count=InitialPresets;
        if(root[PresetSlots]!=null && (root[PresetSlots] is not JsonValue v ||
            !v.TryGetValue<int>(out count) || count<InitialPresets || count>MaximumPresets))return null;
        if(count==MaximumPresets){reason="装扮预设橱窗已达到6个，扩展券已保留。";return null;}
        if(root[PresetCooldown] is JsonValue timer && timer.TryGetValue<long>(out long until) && now<until)
        {reason="装扮预设扩展券冷却中，请稍后再试。";return null;}
        root[PresetSlots]=count+1;
        root[PresetCooldown]=now+5000;
        return CommitCharacterState(row,WithInventory(root.ToJsonString(),bag));
    }
}

public static partial class Packets
{
    // N1585: current index, count, then index / string length / item count
    // for each empty preset. Keep the original two-slot selection byte-for-byte.
    internal static byte[] AvatarPresets1585(CharRow row)
    {
        int count=CharStore.AvatarPresetSlots(row);
        var data=new byte[2+6*count];
        data[1]=(byte)count;
        for(int i=0;i<count;i++)data[2+6*i]=(byte)i;
        return data;
    }
}

public sealed partial class GameServer
{
    private async Task UsePresetVoucherAsync(Stream stream,GameSession s,ushort slot,byte[] body,bool action)
    {
        string reason="请在普通城镇使用装扮预设橱窗扩展券。";
        CharRow? after=null;
        if(CurrentPlayer(s) && s.Selected is {} row && s.Phase=="Town" && !DuelChannel(s))
        {
            reason="请重新选择装扮预设橱窗扩展券。";
            if(!action || (body[2]==0 && BitConverter.ToUInt32(body,3)==0 && BitConverter.ToUInt64(body,11)==0))
                after=_store.ExpandAvatarPreset(row,slot,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),out reason);
        }
        if(after==null)
        {
            if(action)await SendTicket507FailAsync(stream,s,slot,220);
            else await SendAsync(stream,s,1,44,Packets.Fail(20),"preset-rejected44");
            if(CurrentPlayer(s))await ActivityFeedbackAsync(stream,s,reason);
            return;
        }
        ApplyTicketRow(s,after);
        if(action)
            await SendAsync(stream,s,1,507,new byte[]{1,(byte)slot,(byte)(slot>>8),0,220,0,0,0},"preset-expanded507");
        else await SendGrowthUseAckAsync(stream,s,slot,CharStore.PresetVoucher,body);
        await SendGrowthSupplyAsync(stream,s,slot,CharStore.PresetVoucher);
        await SendAsync(stream,s,0,1585,Packets.AvatarPresets1585(after),"preset-expanded1585");
        await ActivityFeedbackAsync(stream,s,$"装扮预设橱窗已扩展至{CharStore.AvatarPresetSlots(after)}个。");
    }
}
