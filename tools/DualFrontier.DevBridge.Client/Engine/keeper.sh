#!/usr/bin/env bash
# Owns the virtual display and the engine of one run, so that neither outlives the tool that asked for
# them. Started by setsid, so that everything here is one process group of its own. Arguments: the run
# directory, the display command, "--", the engine command.
#
# Standard input is the pipe of the tool that started it. When it ends before the line "keep" - the tool
# has died - the whole group is ended. After "keep" the pipe is not watched, and the group lives until the
# engine ends.
#
# What a tool learns, one line each in $run/record: "display PID START", "number N", "engine PID START",
# "exit CODE", "done". START is the start time of /proc/PID/stat, which names one process.
run=$1; shift
exec 3<&0 </dev/null >>"$run/keeper.log" 2>&1
# Whatever else the caller held open must not stay open for as long as the engine runs.
for fd in /proc/$$/fd/*; do
    fd=${fd##*/}
    if ((fd > 3 && fd != 255)); then eval "exec $fd>&-"; fi
done 2>/dev/null

display=()
while [[ $1 != -- ]]; do display+=("$1"); shift; done
shift

record() { printf '%s\n' "$*" >>"$run/record"; }
# The fields of /proc/PID/stat after the command name: state, parent, group, ..., start time (field 19 of them).
stat_of() { local s; read -r s <"/proc/$1/stat" 2>/dev/null || return 1; s=${s##*) }; fields=($s); }
started() { stat_of "$1" && printf '%s' "${fields[19]}"; }

# Without a group of its own, ending the group would end the tool that started this.
stat_of $$
if [[ ${fields[2]} != "$$" ]]; then echo "not the leader of its own process group"; record done; exit 70; fi

# The keeper must survive the signal it sends to its group, to take the display down and to record. The
# signals are caught here and not ignored: a child would inherit that, and the engine must end by them.
trap : TERM INT HUP

(
    trap '' TERM
    if IFS= read -r word <&3 && [[ $word == keep ]]; then exit 0; fi
    record pipe-closed
    kill -TERM -- "-$$"
    for ((i = 0; i < 100; i++)); do sleep 0.1; done
    # An engine that ignores the signal goes first and alone, so that the keeper still writes how it ended.
    while read -r what pid start; do
        if [[ $what == engine && $(started "$pid") == "$start" ]]; then kill -KILL "$pid"; fi
    done <"$run/record"
    for ((i = 0; i < 50; i++)); do sleep 0.1; done
    kill -KILL -- "-$$"
) &
watcher=$!
exec 3<&-

"${display[@]}" -displayfd 4 4>"$run/display" >>"$run/display.log" 2>&1 &
x=$!
record display "$x" "$(started "$x")"

stop_display() {
    kill -TERM "$x" 2>/dev/null
    for ((i = 0; i < 100; i++)); do kill -0 "$x" 2>/dev/null || break; sleep 0.1; done
    kill -KILL "$x" 2>/dev/null
    wait "$x" 2>/dev/null
}

until read -r number 2>/dev/null <"$run/display"; do
    if ! kill -0 "$x" 2>/dev/null; then
        record display-failed
        kill -KILL "$watcher" 2>/dev/null
        record done
        exit 1
    fi
    sleep 0.05
done
record number "$number"

DISPLAY=":$number" "$@" >>"$run/engine.log" 2>&1 &
engine=$!
# From here on no child that must end by them is started. A caught signal would interrupt the wait, and a
# second wait may never return when the engine has ended meanwhile.
trap '' TERM INT HUP
record engine "$engine" "$(started "$engine")"

wait "$engine"
record exit "$?"

stop_display
kill -KILL "$watcher" 2>/dev/null
record done
