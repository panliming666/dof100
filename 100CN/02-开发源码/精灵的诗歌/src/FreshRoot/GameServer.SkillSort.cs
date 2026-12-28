#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    // Only accept a provable permutation of the existing 14 hotkeys.
    // Do not infer new skills, remove skills, edit levels or charge SP.
    internal static Dictionary<int,(int Level,int Slot)>? SortedHotkeys(
        Dictionary<int,(int Level,int Slot)> current,byte[] body)
    {
        if(body.Length!=28)return null;
        var pending=current.Where(p=>p.Value.Slot is >=0 and <14).Select(p=>p.Key).ToHashSet();
        if(pending.Count==0)return null;
        var next=new Dictionary<int,(int Level,int Slot)>(current);
        for(int slot=0;slot<14;slot++)
        {
            int skill=BitConverter.ToUInt16(body,slot*2);
            if(skill==ushort.MaxValue)continue;
            if(!pending.Remove(skill))return null;
            next[skill]=(current[skill].Level,slot);
        }
        return pending.Count==0?next:null;
    }

    private async Task HandleSkillSortAsync(Stream stream,GameSession s,byte[] body)
    {
        bool valid=CurrentPlayer(s) && s.Phase=="Town";
        CharRow? saved=null;
        if(valid)
        {
            var row=s.Selected!;
            var old=CharStore.GetSkills(row);
            if(SortedHotkeys(old,body) is {} sorted)
                saved=sorted.All(p=>old[p.Key]==p.Value) ? row :
                    _store.CommitSkillPlan(row,sorted,CharStore.GetSpSpent(row));
        }
        if(saved!=null)ApplyTicketRow(s,saved);
        await SendAsync(stream,s,1,778,saved==null?Packets.Fail(20):new byte[]{1},
            saved==null?"skill-sort-rejected778":"skill-sort-saved778");
        if(valid)await SendAsync(stream,s,0,19,SkillPacketFor(s),"skill-sort-sync19");
    }
}
