"use strict";

const STOP_WORDS = /^(the|a|an|in|to|of|is|it|do|can|you|i|me|my|how|what|with|for|and|or|please|that|this)$/i;

function localTitle(prompt, answer) {
  const words = (prompt.match(/[\p{L}\p{N}][\p{L}\p{N}+#.-]*/gu) || [])
    .filter(word => word.length <= 30 && !STOP_WORDS.test(word));
  while (words.length < 3) words.push(["Chat", "Discussion", "Notes"][words.length]);
  const title = words.slice(0, 4).join(" ").slice(0, 80);
  const icon = /sql|code|function|bug|\bclass\b|\bapi\b/i.test(prompt + answer.slice(0, 200)) ? "💻" : "💬";
  return title ? icon + " " + title[0].toUpperCase() + title.slice(1) : "";
}

function compressHistory(messages, windowTokens) {
  if (messages.length <= 4) return { messages, memory: "" };
  const estimate = messages.reduce((total, turn) => total + turn.content.length +
    (Array.isArray(turn.file_attachments) ? turn.file_attachments.reduce((n, file) => n + (typeof file?.content === "string" ? file.content.length : 0), 0) : 0), 0) / 4;
  if (estimate < windowTokens * .8) return { messages, memory: "" };
  const memory = messages.slice(0, -4).slice(-24).map(turn => {
    const text = turn.content.replace(/\s+/g, " ").trim();
    const quote = text.length <= 250 ? text : text.slice(0, 165) + " … " + text.slice(-75);
    return turn.role + ": " + quote;
  }).join("\n");
  return { messages: messages.slice(-4), memory };
}

module.exports = { localTitle, compressHistory };
