#!/bin/sh
# A codex app-server that answers from a script; what the message says picks the turn. Every line it gets goes to $0.log.
T='"threadId":"thr_1"'
turn() { echo "{\"method\":\"turn/completed\",\"params\":{$T,\"turn\":{\"id\":\"turn_1\",\"items\":[],\"durationMs\":2000,$1}}}"; }
while IFS= read -r line; do
  printf '%s\n' "$line" >> "$0.log"
  id=$(printf '%s' "$line" | sed -n 's/.*"id":\([0-9]*\),"params".*/\1/p')
  case "$line" in
    *'"method":"initialize"'*) echo "{\"id\":$id,\"result\":{\"userAgent\":\"fake\"}}" ;;
    *'"method":"account/read"'*)
      if [ -f "$0.loggedout" ]; then echo "{\"id\":$id,\"result\":{\"account\":null,\"requiresOpenaiAuth\":true}}"
      else echo "{\"id\":$id,\"result\":{\"account\":{\"type\":\"chatgpt\",\"email\":null,\"planType\":\"plus\"},\"requiresOpenaiAuth\":true}}"; fi ;;
    *'"method":"model/list"'*)
      echo "{\"id\":$id,\"result\":{\"data\":[{\"id\":\"gpt-a\",\"model\":\"gpt-a\",\"displayName\":\"GPT A\",\"description\":\"For everyday work\",\"hidden\":false,\"isDefault\":true},{\"id\":\"gpt-b\",\"model\":\"gpt-b\",\"displayName\":\"GPT B\",\"description\":\"Small and fast\",\"hidden\":false,\"isDefault\":false},{\"id\":\"gpt-x\",\"model\":\"gpt-x\",\"displayName\":\"Hidden\",\"description\":\"\",\"hidden\":true,\"isDefault\":false}],\"nextCursor\":null}}" ;;
    *'"method":"thread/items/list"'*)
      echo "{\"id\":$id,\"result\":{\"data\":[{\"turnId\":\"t\",\"item\":{\"type\":\"agentMessage\",\"id\":\"m1\",\"text\":\"Four.\"}},{\"turnId\":\"t\",\"item\":{\"type\":\"userMessage\",\"id\":\"u1\",\"content\":[{\"type\":\"text\",\"text\":\"Two plus two?\"}]}}],\"nextCursor\":null}}" ;;
    *'"method":"thread/start"'*|*'"method":"thread/resume"'*)
      echo "{\"id\":$id,\"result\":{\"thread\":{\"id\":\"thr_1\"},\"model\":\"gpt-a\"}}" ;;
    *'"method":"turn/start"'*)
      echo "{\"id\":$id,\"result\":{\"turn\":{\"id\":\"turn_1\",\"status\":\"inProgress\",\"items\":[]}}}"
      case "$line" in
        *'run it'*)
          echo "{\"method\":\"item/started\",\"params\":{$T,\"turnId\":\"turn_1\",\"item\":{\"type\":\"commandExecution\",\"id\":\"c1\",\"command\":\"/bin/zsh -lc 'git push'\",\"commandActions\":[{\"type\":\"unknown\",\"command\":\"git push\"}],\"cwd\":\"/tmp\",\"status\":\"inProgress\"}}}"
          echo "{\"method\":\"item/commandExecution/requestApproval\",\"id\":\"ask-7\",\"params\":{$T,\"turnId\":\"turn_1\",\"itemId\":\"c1\",\"command\":\"/bin/zsh -lc 'git push'\",\"cwd\":\"/tmp\",\"reason\":\"Needs the network\"}}" ;;
        *'wait'*) # a stopped command gets no item/completed, as in the real Codex
          echo "{\"method\":\"item/started\",\"params\":{$T,\"turnId\":\"turn_1\",\"item\":{\"type\":\"commandExecution\",\"id\":\"c1\",\"command\":\"sleep 40\",\"commandActions\":[],\"cwd\":\"/tmp\",\"status\":\"inProgress\"}}}" ;;
        *'log in'*) turn '"status":"failed","error":{"message":"401","codexErrorInfo":"unauthorized"}' ;;
        *)
          echo "{\"method\":\"item/agentMessage/delta\",\"params\":{$T,\"turnId\":\"turn_1\",\"itemId\":\"m1\",\"delta\":\"Hel\"}}"
          echo "{\"method\":\"item/agentMessage/delta\",\"params\":{\"threadId\":\"thr_sub\",\"turnId\":\"x\",\"itemId\":\"m9\",\"delta\":\"SUBAGENT\"}}"
          echo "{\"method\":\"item/agentMessage/delta\",\"params\":{$T,\"turnId\":\"turn_1\",\"itemId\":\"m1\",\"delta\":\"lo\"}}"
          echo "{\"method\":\"item/completed\",\"params\":{$T,\"turnId\":\"turn_1\",\"item\":{\"type\":\"agentMessage\",\"id\":\"m1\",\"text\":\"Hello\"}}}"
          echo "{\"method\":\"thread/tokenUsage/updated\",\"params\":{$T,\"turnId\":\"turn_1\",\"tokenUsage\":{\"last\":{\"inputTokens\":1000,\"cachedInputTokens\":400,\"outputTokens\":50,\"reasoningOutputTokens\":0,\"totalTokens\":1050},\"total\":{\"inputTokens\":9000,\"cachedInputTokens\":400,\"outputTokens\":90,\"reasoningOutputTokens\":0,\"totalTokens\":9090},\"modelContextWindow\":200000}}}"
          turn '"status":"completed"' ;;
      esac ;;
    *'"method":"turn/interrupt"'*) echo "{\"id\":$id,\"result\":{}}"; turn '"status":"interrupted"' ;;
    *'"id":"ask-7"'*'accept'*)
      echo "{\"method\":\"serverRequest/resolved\",\"params\":{$T,\"requestId\":\"ask-7\"}}"
      echo "{\"method\":\"item/completed\",\"params\":{$T,\"turnId\":\"turn_1\",\"item\":{\"type\":\"commandExecution\",\"id\":\"c1\",\"command\":\"/bin/zsh -lc 'git push'\",\"commandActions\":[{\"type\":\"unknown\",\"command\":\"git push\"}],\"cwd\":\"/tmp\",\"status\":\"completed\",\"exitCode\":0,\"aggregatedOutput\":\"pushed\"}}}"
      turn '"status":"completed"' ;;
    *'"id":"ask-7"'*)
      echo "{\"method\":\"item/completed\",\"params\":{$T,\"turnId\":\"turn_1\",\"item\":{\"type\":\"commandExecution\",\"id\":\"c1\",\"command\":\"git push\",\"commandActions\":[],\"cwd\":\"/tmp\",\"status\":\"declined\"}}}"
      turn '"status":"completed"' ;;
  esac
done
