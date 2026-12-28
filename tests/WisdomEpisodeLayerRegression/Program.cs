// Pure routing regression: fixed original public CN100 descriptors only.
// No player creation, authentication, runtime mutation, DB, or quest award.
using FreshRoot;

int cases=0;
void Check(bool ok)
{
    if(!ok) throw new InvalidOperationException("WISDOM_EPISODE_LAYER_REGRESSION_FAIL");
    cases++;
}
byte[] Request(int size=64,byte x=2,byte y=0,byte layer=1)
{
    var body=new byte[size];
    if(size>10){body[0]=x;body[1]=y;body[10]=layer;}
    return body;
}
bool Layer(uint dungeon=100000197,uint map=100000485,int room=2,byte[]? body=null,
    bool owner=true,bool normal=true,bool accepted=true,bool phase=true,bool alive=true,bool forwardOpen=true) =>
    GameServer.WisdomEpisodeLayerRequest(dungeon,map,room,body??Request(),owner,normal,accepted,phase,alive,forwardOpen);

// The same-cell ordinary lookup would otherwise replay the surface room.
// Both original alternate-layer directions must take the dedicated route.
var gate=StoryEntry.ForSelection(null,100000197);
Check(gate is {Gate:182,Level:96,Party:1} && gate.Active.SequenceEqual(new uint[]{12176}));
Check(Packets.DungeonRooms(100000197).SequenceEqual(new uint[]{100000483,100000484,100000485}));
Check(Packets.RoomAt(100000197,2,0)==(100000485u,2));
Check(!SirocoQuestChain.Layouts.Value.Any(l=>l.Quest==12176||l.Dungeon==100000197));
Check(!Packets.IsBossRoom(100000485)&&Packets.IsBossRoom(100000656));
Check(Packets.RoomMonsterCount(100000656)==1);
Check(Layer());
Check(Layer(map:100000656));
Check(Layer(body:Request(100)));
Check(Layer(map:100000656,body:Request(100)));
// Preserve the existing surface lookup and reject alternate or malformed
// requests without reaching the early special dispatch path.
Check(!Layer(body:Request(layer:0)));
Check(!Layer(body:Request(layer:2)));
Check(!Layer(body:Request(x:1)));
Check(!Layer(body:Request(y:1)));
Check(!Layer(body:Request(0)));
Check(!Layer(body:Request(63)));
Check(!Layer(body:Request(101)));
Check(!Layer(dungeon:100000196));
Check(!Layer(map:100000483));
Check(!Layer(map:100000484));
Check(!Layer(room:1));
Check(!Layer(owner:false));
Check(!Layer(normal:false));
Check(!Layer(accepted:false));
Check(!Layer(phase:false));
Check(!Layer(alive:false));
Check(!Layer(forwardOpen:false));
Check(Layer(map:100000656,forwardOpen:false));
Console.WriteLine($"WISDOM_EPISODE_LAYER_REGRESSION_PASS cases={cases}");
