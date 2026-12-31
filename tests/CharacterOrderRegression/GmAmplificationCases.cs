using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using FreshRoot;

internal static class GmAmplificationCases
{
    internal static async Task Run(AppConfig cfg, CharStore store, FileLog log, string output, Action<bool,string> check)
    {
        var suffix=Guid.NewGuid().ToString("N")[..8];
        var account="amp_"+suffix;
        store.EnsureAccount(account);
        var role=store.CreateCharacter(account,"Amp"+suffix,0,0)!;
        const int weapon=101011025;
        var options=JsonSerializer.SerializeToElement(CharStore.ItemOptions(weapon));
        string[] names=["强化","力量","智力","体力","精神"];
        int[] books=[0,1184,1185,1186,1187];
        int[] native=[0,3,4,1,2];
        for(int attr=0;attr<names.Length;attr++)
        {
            var gift=CharStore.PanelGifts(role,"mail",JsonSerializer.SerializeToElement(new{
                items=new[]{new{itemId=weapon,level=31,count=1,attribute=attr,forge=8}}
            })).Single().Gear!;
            check(options.GetProperty("attributes")[attr].GetString()==names[attr] &&
                  gift.Type==native[attr] && gift.Value==(attr==0?0:7) && gift.Upgrade==31 && gift.Forge==8 &&
                  (attr==0 || gift.Type==EquipmentCraftCatalog.Data.Value.Books[books[attr]][1]) &&
                  CharStore.SwapGmCraftAttribute(gift.Type)==attr,"GM gift and native book agree for "+names[attr]);
        }

        var myth=CharStore.GmGiftCraft(100060773,1,31);
        check(myth is {Type:3,Value:8} && CharStore.GmAmplificationValue(myth.Item,3,myth with{Value=11})==11 &&
              CharStore.GmAmplificationValue(myth.Item,0,myth)==0,"GM mythic base, existing roll and reinforcement");
        var game=new GameServer(cfg,store,log);
        var batch=Guid.NewGuid().ToString("N");
        var plan=JsonSerializer.SerializeToElement(new{batch,itemId=weapon,count=1,gold=0,text="amp",
            level=31,attribute=1,targets=new[]{role.Id}});
        await game.DeliveryAsync("full-prepare",role,plan);
        var send=JsonSerializer.SerializeToElement(new{batch,target=role.Id});
        var results=await Task.WhenAll(game.DeliveryAsync("full-mail",role,send),game.DeliveryAsync("full-mail",role,send));
        var receipts=results.Select(r=>JsonSerializer.SerializeToElement(r)).ToArray();
        var id=ulong.Parse(receipts[0].GetProperty("targets")[0].GetProperty("mailId").GetString()!);
        check(id>0 && receipts.All(r=>r.GetProperty("attribute").GetInt32()==1 &&
            r.GetProperty("targets")[0].GetProperty("mailId").GetString()==id.ToString()),
            "GM retry returns one strength mail with the original UI selection");
        using var stream=new MemoryStream();
        var session=new GameSession{Authed=true,Account=account,Selected=role,Stream=stream,Phase="Town",
            Roster=store.ListCharacters(account),BackpackInitSent=true,GamePort=cfg.GamePort};
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
        online[role.Id]=session;
        var extract=typeof(GameServer).GetMethod("HandleMailboxExtractAsync",flags)!;
        byte[] body=[1,0,0,0,..BitConverter.GetBytes(id*1000+1)];
        await (Task)extract.Invoke(game,[stream,session,body])!;
        await (Task)extract.Invoke(game,[stream,session,body])!;
        var saved=new CharStore(cfg,log,output).ListCharacters(account).Single();
        var target=CharStore.GetInventory(saved).Single(i=>i.ItemId==weapon);
        var gear=CharStore.GetCraftState(saved)[target.Slot];
        var view=CharStore.GmGear(saved).Select(o=>JsonSerializer.SerializeToElement(o))
            .Single(e=>e.GetProperty("slot").GetInt32()==target.Slot);
        check(target.Count==1 && gear.Item==weapon && gear.Upgrade==31 && gear.Type==3 && gear.Value==7 &&
            view.GetProperty("attribute").GetInt32()==1,"GM +31 strength survives C95, repeat claim, reload and readback");
    }
}
