#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    // Persist the character receipt and the account balance together. A
    // failed write can be retried without publishing a phantom catalogue.
    internal CharRow? CreditWisdomPieces(CharRow row, DateTimeOffset entered, byte difficulty, out uint piece)
    {
        piece=0;
        int count=DungeonRewards.WisdomPieceCount(difficulty);
        if(PostgresUp || entered==default || count==0)return null;
        lock(_gate)
        {
            var root=JsonNode.Parse(row.StateJson)!.AsObject();
            var receipts=(root["dungeon_reward_receipts"]??=new JsonObject()).AsObject();
            string key=$"wisdom-piece:{entered.UtcTicks}";
            if(receipts.ContainsKey(key))return row;
            var data=AdventureData(row.AccountId);
            var pieces=new Dictionary<uint,long>(data.EpicPieces??new());
            uint id=DungeonRewards.WisdomPiece();
            long before=pieces.GetValueOrDefault(id);
            if(before<0 || before>long.MaxValue-count)return null;
            pieces[id]=before+count;
            receipts[key]=true;
            var result=CommitTeamAndCharacter(row,data with {EpicPieces=pieces},root.ToJsonString(),row.Level);
            if(result!=null)piece=id;
            return result;
        }
    }
}

public sealed partial class GameServer
{
    private async Task<bool> SettleWisdomPiecesAsync(Stream stream,GameSession s)
    {
        if(!CurrentPlayer(s) || s.Selected is not {} row || s.DungeonId!=CharStore.WisdomDungeon ||
           s.Phase!="Dungeon" || !s.SettlementStarted || s.SettlementPublished || !s.WisdomLootGranted ||
           s.MapId!=s.WisdomBossMap || !Packets.IsWisdomBossMap(s.MapId) || !StoryRoomCleared(s,s.MapId))
            return false;
        var saved=_store.CreditWisdomPieces(row,s.DungeonEnteredAt,s.DungeonDifficulty,out uint piece);
        if(saved==null)
        {
            _log.Write($"DIAG wisdom-pieces-save-failed char={row.Id} difficulty={s.DungeonDifficulty}");
            return false;
        }
        if(piece!=0)
        {
            ApplyTicketRow(s,saved);
            await SendEpicPieceListAsync(stream,s);
            _log.Write($"DIAG wisdom-pieces char={row.Id} difficulty={s.DungeonDifficulty} piece={piece} count={DungeonRewards.WisdomPieceCount(s.DungeonDifficulty)}");
        }
        return true;
    }
}
