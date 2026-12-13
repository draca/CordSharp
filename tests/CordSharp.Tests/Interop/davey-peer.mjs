// DAVE members on Davey (@snazzah/davey), driven by DaveInteropTests over stdin/stdout.
// One JSON request per line: {"session": name, "cmd": ..., ...}; binary values are base64.
// Each reply is one JSON line: {"ok": true, ...} or {"ok": false, "error": message}.
import { createInterface } from "node:readline";
import { DAVESession, MediaType, ProposalsOperationType } from "@snazzah/davey";

const sessions = new Map();
const b64 = (data) => (data ? Buffer.from(data).toString("base64") : null);
const bytes = (s) => Buffer.from(s, "base64");

function handle(req) {
  const s = sessions.get(req.session);
  switch (req.cmd) {
    case "create":
      sessions.set(req.session, new DAVESession(1, req.userId, req.channelId));
      return {};
    case "setExternalSender":
      s.setExternalSender(bytes(req.data));
      return {};
    case "keyPackage":
      return { data: b64(s.getSerializedKeyPackage()) };
    case "processProposals": {
      const op = req.revoke ? ProposalsOperationType.REVOKE : ProposalsOperationType.APPEND;
      const result = s.processProposals(op, bytes(req.data), req.recognized);
      return { commit: b64(result.commit), welcome: b64(result.welcome) };
    }
    case "processWelcome":
      s.processWelcome(bytes(req.data), req.recognized);
      return {};
    case "processCommit":
      s.processCommit(bytes(req.data));
      return {};
    case "transition":
      s.prepareTransition(req.id, 1);
      s.executeTransition(req.id);
      return {};
    case "state":
      return {
        epoch: s.epoch === null ? null : Number(s.epoch),
        authenticator: b64(s.getEpochAuthenticator()),
        users: s.getUserIds(),
      };
    case "encrypt":
      return { data: b64(s.encryptOpus(bytes(req.data))) };
    case "decrypt":
      return { data: b64(s.decrypt(req.userId, MediaType.AUDIO, bytes(req.data))) };
    default:
      throw new Error(`unknown command ${req.cmd}`);
  }
}

createInterface({ input: process.stdin }).on("line", (line) => {
  let reply;
  try {
    reply = { ok: true, ...handle(JSON.parse(line)) };
  } catch (e) {
    reply = { ok: false, error: String(e?.message ?? e) };
  }
  process.stdout.write(JSON.stringify(reply) + "\n");
});
