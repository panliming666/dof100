using FreshRoot;
using System.Reflection;
using System.Text.Json.Nodes;

internal static class DecemberAuditCases
{
    internal static void Rules(Action<bool,string> check)
    {
        PlayerReportCases.Rules(check);
        var row=new CharRow(1,"test",0,"test",100,0,"{}");
        var cart=new uint[]{105314,105314,105737,105314,105737};
        check(cart.Select((id,i)=>GameServer.CartLine(id,i,cart.Length)).Select((b,i)=>
            b[0]==1 && BitConverter.ToUInt32(b,6)==cart[i] && BitConverter.ToInt32(b,10)==i &&
            BitConverter.ToInt32(b,14)==4).All(ok=>ok),"C64 preserves every basket position and final index");
        check(GameServer.CartLine(105314,0,1).Skip(10).All(b=>b==0),"single purchase reports position zero");
        byte[] book=[2,..new byte[13],..BitConverter.GetBytes(12),..Enumerable.Repeat((byte)65,12)];
        check(GameServer.ValidBookRequest(book) && !GameServer.ValidBookRequest(book[..^1]) &&
              !GameServer.ValidBookRequest([..book,1,0]) && GameServer.ValidBookRequest(new byte[14]),
              "C205 validates counted names and retains the old book format");
        check(!CharStore.SeparateCopies(490025095) && CharStore.PlaceInBag(row,[],490025095,2,out _),
            "owned golden books can share a slot");
        check(Enumerable.Range(0,16).All(job=>Enumerable.Range(0,4).All(i=>
            AvatarOptionRules.CanWear(row with {Job=job},401590160+i,0))),"four aura variants support all 16 jobs");
        check(Enumerable.Range(0,32).All(i=>TitleRolls.Draw(TitleRolls.Table(490710808+i))>0) &&
            DirectBeads.TargetAllowed(490710808,400330435) && !DirectBeads.TargetAllowed(490710808,400330437),
            "32 weighted title tables restrict targets");
        byte[] packet=new byte[153];
        BitConverter.GetBytes(400330435).CopyTo(packet,2);
        Packets.ApplyCraftAttributes(packet,0,9,new(){[9]=new(400330435,TitleTable:10001,TitleOption:131)},new());
        check(BitConverter.ToUInt16(packet,97)==10001 && BitConverter.ToUInt16(packet,99)==131,
            "equipment refresh carries both random title fields");
        var profile=new NativeGameOptions().WithInput(1417,1,[31,0]).WithInput(498,1,[2,1,0,0,0,2,0,0,0]);
        check(profile.Character(1).SkippedStories.SequenceEqual(new ushort[]{31}) &&
              profile.Character(1).TrackedQuests.SequenceEqual(new uint[]{1,2}) &&
              profile.Character(2).TrackedQuests.Length==0,"story and tracked quest preferences are isolated by character");
        check(ReferenceEquals(profile,profile.WithInput(498,1,[1])) &&
            ReferenceEquals(profile,profile.WithInput(1417,1,[31,0])) &&
            profile.WithInput(498,1,[0]).Character(1).TrackedQuests.Length==0,"ignore malformed and repeated inputs and accept clear");
        var skills=new Dictionary<int,(int Level,int Slot)>{{3,(10,0)},{6,(2,1)},{9,(1,102)}};
        byte[] order=[6,0,3,0,..Enumerable.Repeat((byte)255,24)];
        check(GameServer.SortedHotkeys(skills,order) is {} next && next[3]==(10,1) && next[9]==(1,102) &&
              GameServer.SortedHotkeys(skills,[9,0,..order[2..]])==null &&
              GameServer.SortedHotkeys(skills,[3,0,..order[2..]])==null,"C778 only permutes known hotkeys without changing levels");
        check(UniqueAvatarRules.Product(1,0,0,false)==401550200 &&
            UniqueAvatarRules.Product(2,0,0,false)==401550235 &&
            UniqueAvatarRules.Allowed(2,39254) && !UniqueAvatarRules.Allowed(2,401550100),"season-specific unique avatar targets");
    }

    internal static void Persistence(AppConfig cfg,CharStore store,FileLog log,string output,Action<bool,string> check)
    {
        PlayerReportCases.Persistence(store,check);
        string suffix=Guid.NewGuid().ToString("N")[..7],account="audit_"+suffix;
        store.EnsureAccount(account);
        var created=store.CreateCharacter(account,"T"+suffix,0,0)!;
        var row=store.SetLevel(account,created.Id,100)!;
        var commit=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,
            null,[typeof(CharRow),typeof(string)],null)!;
        var state=JsonNode.Parse(row.StateJson)!.AsObject();
        int crystal=CharStore.BagRange(row,490706388).Start;
        state["cera"]=10000;
        state["personal_cargo_items"]=new JsonArray(new JsonArray(5,490025095,4));
        state["inventory"]=new JsonArray(new JsonArray(crystal,490706388,14),new JsonArray(9,400330435,1),
            new JsonArray(10,101000718,1),new JsonArray(66,490710808,1),new JsonArray(67,490025095,2));
        state["avatar_inventory"]=new JsonArray(new JsonArray(0,39254,3,1700000000,1,0),
            new JsonArray(1,39255,3,1700000000,1,0),new JsonArray(2,39254,3,1700000000,1,0));
        row=(CharRow)commit.Invoke(store,[row,state.ToJsonString()])!;
        var food=store.PlanPurchaseItem(row,new(24,10,20),2,-1,-1,false,0,0,1700000000);
        check(food!=null && PetInventory.Read(food.Row).Any(x=>x.Item==24 && x.Serial==20 && PetInventory.IsFoodSlot(x.Slot)) &&
            CharStore.GetInventory(food.Row).All(x=>x.ItemId!=24),"pet food purchase grants the dedicated stack");
        check(store.NpcCounts(row,26,DateTimeOffset.UtcNow).SequenceEqual(new byte[]{1}.Concat(new byte[16])),
            "ordinary NPC C707 returns four empty groups without granting purchases");
        check(store.SwapCargoSlots(row,2,5,0,7,0)==null,"stale cargo drag is rejected");
        row=store.SwapCargoSlots(row,2,5,0,490025095,0)!;
        check(row!=null && CharStore.GetPersonalCargo(row).Single()==(2,490025095,4),"reverse drag moves the whole personal cargo stack");
        var amp=store.UseAmplifyBook(row!,2,10,101000718,67,490025095,2);
        check(amp!=null && amp.Remaining==1 && amp.State.Upgrade is >=3 and <=6 && amp.State.Type==2,
            "golden book uses one copy and grants a weighted level");
        row=store.ApplyJourneyBead(amp!.Row,66,490710808,0,9)!;
        check(row!=null && CharStore.GetCraftState(row)[9] is {TitleTable:10001,TitleOption:>0,EnchantCard:0},
            "title draw is committed with the bead debit");
        byte[] Request(int mode,int slot,int first,int second,int target,int ability=0)=>
            [..new byte[13],..new[]{mode,slot,first,second,target,401550200,ability,1}.SelectMany(i=>BitConverter.GetBytes(i))];
        check(store.UpgradeAvatar(row!,Request(2,crystal,1,1,-1),0)==null &&
            store.UpgradeAvatar(row!,Request(0,crystal,-1,-1,0,254),0)==null,"duplicate sources and invalid ability rejected");
        var lost=store.UpgradeAvatar(row!,Request(0,crystal,-1,-1,0),9999);
        check(lost is {Upgraded:false,Product:490706389,Gauge:1} && CharStore.GetAvatarInventory(lost.Row).Count==3 &&
            CharStore.GetInventory(lost.Row).Any(i=>i.ItemId==490706389 && i.Count==lost.Value),"failed upgrade preserves target and awards shards");
        check(store.UpgradeAvatar(row!,Request(0,crystal,-1,-1,0),0)==null,"stale upgrade cannot charge twice");
        var won=store.UpgradeAvatar(lost!.Row,Request(0,crystal,-1,-1,0),0);
        check(won is {Upgraded:true,Gauge:0} && CharStore.GetAvatarInventory(won.Row).Any(i=>i.Slot==0 && i.ItemId==401550200),
            "upgrade replaces the rare target and resets energy");
        var fused=store.UpgradeAvatar(won!.Row,Request(2,crystal,1,2,-1),9999);
        check(fused is {Upgraded:true} && CharStore.GetAvatarInventory(fused.Row).Count==2 &&
            !CharStore.GetInventory(fused.Row).Any(i=>i.ItemId==490706388),"guaranteed fusion consumes two rares and twelve crystals");
        state=JsonNode.Parse(fused!.Row.StateJson)!.AsObject();
        state["avatar_inventory"]=new JsonArray(new JsonArray(0,39254,3,1700000000,1,0),
            new JsonArray(1,401550102,3,1700000000,1,0),new JsonArray(2,401550103,3,1700000000,1,0));
        row=(CharRow)commit.Invoke(store,[fused.Row,state.ToJsonString()])!;
        var alternate=store.UpgradeAvatar(row,Request(1,-1,1,2,0),9999);
        check(alternate is {Upgraded:false,Gauge:1} &&
            CharStore.GetAvatarInventory(alternate.Row).Single().ItemId==39254 &&
            CharStore.GetInventory(alternate.Row).Any(i=>i.Slot>=289 && i.ItemId==alternate.Product),
            "two advanced outfits grant emblems on failure without consuming the rare target");
        store.SaveNativeOptions(account,created.Id,498,[1,17,48,0,0]);
        store.SaveNativeOptions(account,created.Id,1417,[31,0]);
        var reopened=new CharStore(cfg,log,output);
        var options=reopened.ReadNativeOptions(account).Character(created.Id);
        check(reopened.UniqueGauge(created)==1 && options.TrackedQuests.Single()==12305 && options.SkippedStories.Single()==31 &&
            CharStore.GetCraftState(reopened.FindCharacter(created.Id)!)[9].TitleOption>0,
            "fresh MySQL reader restores preferences and random title data");
    }
}
