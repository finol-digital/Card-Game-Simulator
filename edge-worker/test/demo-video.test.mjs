import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { runInNewContext } from "node:vm";
import test from "node:test";

const read = file => readFile(new URL("../../docs/" + file, import.meta.url), "utf8");
const source = await read("assets/js/site.js");

const posterPath = /^\/assets\/img\/(?:[\w-]+\/)*[\w-]+(?:\.[\w-]+)*\.(?:png|webp)$/;

test("poster paths accept packaged versions and stay in the image directory", () => {
  assert.match("/assets/img/demo-poster-v1.174.18.webp", posterPath);
  for (const path of ["/assets/img/../secret.webp", "/assets/img/demo..webp", "/assets/js/poster.webp",
    "https://example.com/assets/img/poster.webp", "/assets/img/poster.svg"]) {
    assert.doesNotMatch(path, posterPath);
  }
});

test("demo publication includes complete metadata and a local poster", async () => {
  const data = await read("_data/demo-video.yml");
  const fields = Object.fromEntries(data.trim().split(/\r?\n/).map(line => {
    const separator = line.indexOf(": ");
    return [line.slice(0, separator), JSON.parse(line.slice(separator + 2))];
  }));
  assert.match(fields.youtube_id, /^[\w-]{11}$/);
  assert.match(fields.upload_date, /^\d{4}-\d{2}-\d{2}/);
  assert.ok(Number.isFinite(Date.parse(fields.upload_date)));
  assert.match(fields.duration, /^PT(?:\d+M)?\d+(?:\.\d+)?S$/);
  assert.ok(fields.title && fields.description);
  assert.match(fields.poster, posterPath);
  assert.ok(fields.poster_width > 0 && fields.poster_height > 0);
  assert.ok((await read(fields.poster.slice(1))).length);
  assert.equal((await read("index.md")).split("{{ demo_watch | escape }}").length, 3);
  assert.ok(!(await read("index.md")).includes(fields.youtube_id));
  assert.ok(!source.includes(fields.youtube_id));
});

function activate(href) {
  let iframe;
  let click;
  const player = { appendChild: element => { iframe = element; } };
  const link = { href, childNodes: [], replaceWith() {} };
  const document = {
    querySelector: selector => ({ "[data-video-player]": player, "[data-video-trigger]": link })[selector],
    createElement: () => ({
      append() {},
      addEventListener(name, handler) { if (name === "click") click = handler; },
      focus() {}
    })
  };
  runInNewContext(source, { document, URL });
  click?.();
  return iframe?.src;
}

test("the enhanced player follows the configured watch link and rejects unsafe targets", () => {
  for (const id of ["aB_12345-67", "9876543210Z"]) {
    assert.equal(activate("https://www.youtube.com/watch?v=" + id),
      "https://www.youtube-nocookie.com/embed/" + id);
  }
  for (const url of ["https://example.com/watch?v=9876543210Z",
    "https://www.youtube.com/watch?v=REPLACE_YOUTUBE_ID", "https://www.youtube.com/watch?v=abc%2Fdefghijk",
    "https://www.youtube.com/other?v=9876543210Z"]) {
    assert.equal(activate(url), undefined);
  }
});
