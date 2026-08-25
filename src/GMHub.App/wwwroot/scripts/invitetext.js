/**
 * Fills a draft-day welcome message from its {tags}.
 *
 * Shared by the Invites screen and the Draft board so the message copied from either is the
 * same text — two copies of this would drift, and the difference would only show up in
 * something already pasted into Discord.
 *
 * ONE pass, not chained replacements: replacing tag by tag re-scans text it has already
 * written, so a value containing something tag-shaped gets expanded twice. Mirrors the host's
 * InviteTemplate.
 */
const TAG_RX = /\{(?:player|franchise|prefix|gm|tier|team|discord invite)\}/gi;

/**
 * @param facts {player, franchise, prefix, gm, tier, team, discordInvite}
 * A blank fact leaves its tag visible rather than a silent gap — an empty space reads as a
 * finished sentence and gets sent.
 */
export function fillInvite(template, facts) {
  const values = {
    "{player}": facts.player,
    "{franchise}": facts.franchise,
    "{prefix}": facts.prefix,
    "{gm}": facts.gm,
    "{tier}": facts.tier,
    "{team}": facts.team,
    "{discord invite}": facts.discordInvite,
  };
  return (template ?? "").replace(TAG_RX, (tag) => {
    const v = values[tag.toLowerCase()];
    return v == null || String(v).trim() === "" ? tag : v;
  });
}

/**
 * Tags still sitting unfilled in a rendered message.
 *
 * This happens for real: a pick can land in the Contracts sheet before the app has resolved
 * which tier and team they joined, so a message built at that moment reads "...drafted you to
 * {franchise}'s {tier} team, {team}!". Pasting that into Discord in front of a new signing is
 * the worst outcome this feature has, so callers check before copying rather than after.
 */
export function unfilledTags(text) {
  return [...new Set((text ?? "").match(TAG_RX) ?? [])];
}

/**
 * Copies text, falling back to a temporary textarea. WebView2 refuses the async clipboard when
 * the window is not focused, which is exactly the case when a copy is triggered from a click
 * that also moved focus.
 */
export async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    ta.select();
    const ok = document.execCommand("copy");
    ta.remove();
    return ok;
  }
}
