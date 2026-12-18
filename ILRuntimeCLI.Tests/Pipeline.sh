set -eu -o pipefail
ilruntime-cli eval 'Game.Team.Players[0].HP' |
  jq -er 'if .ok and .partial == false and .data.kind == "scalar"
          then .data.value else error(tostring) end'

if report=$(ilruntime-cli exec --stdin <<'CS'
var players = Game.Team.Players;
Report.WriteLine("Checking " + players.Length + " players");
var count = 0;
for (int i = 0; i < players.Length; i++)
{
    var player = players[i];
    if (player == null) continue;
    int hp = player.HP;
    if (hp > 0) continue;
    Report.Row(("index", i), ("name", player.Name), ("hp", hp));
    count++;
}
return count;
CS
); then
  printf '%s\n' "$report" | jq -er 'if .ok and .partial == false then .data.value else error(tostring) end'
else
  printf '%s\n' "$report" >&2
  exit 1
fi

printf '%s\n' "$report" | jq -r '.output[] | select(.kind == "text") | .text'
printf '%s\n' "$report" |
  jq -r '[.output[] | select(.kind == "row") | .fields]
         | sort_by(.hp)[] | [.index, .name, .hp] | @tsv'
