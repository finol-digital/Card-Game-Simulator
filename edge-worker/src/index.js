const SOCIAL_REDIRECTS = new Map([
  ["/bluesky", "https://bsky.app/profile/cardgamesim.bsky.social"],
  ["/bsky", "https://bsky.app/profile/cardgamesim.bsky.social"],
  ["/create", "https://github.com/finol-digital/Card-Game-Simulator/wiki/Crash-Course-into-Game-Development-with-CGS"],
  ["/discord", "https://discord.gg/RkCCAXb5sz"],
  ["/facebook", "https://www.facebook.com/cardgamesimulator/"],
  ["/games", "https://cgs.games/"],
  ["/github", "https://github.com/finol-digital/Card-Game-Simulator"],
  ["/play", "https://cgs.gg/"],
  ["/reddit", "https://www.reddit.com/r/CardGameSimulator/"],
  ["/share", "https://cgs.games/"],
  ["/twitter", "https://twitter.com/cardgamesim"],
  ["/wiki", "https://github.com/finol-digital/Card-Game-Simulator/wiki"],
  ["/x", "https://x.com/cardgamesim"]
]);

const SOCIAL_HOST_REDIRECTS = new Map(
  [...SOCIAL_REDIRECTS].map(([path, target]) => [`${path.slice(1)}.cardgamesimulator.com`, target])
);

const SITE_REDIRECTS = new Map([
  ["/PRIVACY.html", "https://www.cardgamesimulator.com/privacy/"]
]);

const MARKDOWN_NOT_FOUND = `# Page not found

The requested page was not found. Check the URL or continue with one of these resources:

- [Card Game Simulator home](https://www.cardgamesimulator.com/)
- [Sitemap](https://www.cardgamesimulator.com/sitemap.xml)
- [Agent guide (llms.txt)](https://www.cardgamesimulator.com/llms.txt)
- [Contact and support](https://www.cardgamesimulator.com/contact/)
`;

function parseQuality(parameter) {
  if (!parameter) {
    return 1;
  }
  const value = Number.parseFloat(parameter.slice(parameter.indexOf("=") + 1));
  return Number.isFinite(value) && value > 0 ? value : 0;
}

/**
 * Returns whether the request explicitly accepts a markdown representation.
 * Only UTF-8 is available; a matching charset range overrides a generic range.
 */
function acceptsMarkdown(acceptHeader) {
  if (!acceptHeader) {
    return false;
  }

  let specificity = -1;
  let selectedQuality = 0;
  for (const mediaRange of acceptHeader.split(",")) {
    const [mediaType, ...parameters] = mediaRange.trim().toLowerCase().split(";");
    if (mediaType.trim() !== "text/markdown") {
      continue;
    }

    const normalized = parameters.map((parameter) => parameter.trim());
    const quality = normalized.find((parameter) => /^q\s*=/.test(parameter));
    const mediaParameters = normalized.filter((parameter) => !/^q\s*=/.test(parameter));
    if (!mediaParameters.every((parameter) => /^charset\s*=\s*(?:utf-8|"utf-8")$/.test(parameter))) {
      continue;
    }

    const rangeSpecificity = mediaParameters.length > 0 ? 1 : 0;
    const usableQuality = parseQuality(quality);
    if (rangeSpecificity > specificity) {
      specificity = rangeSpecificity;
      selectedQuality = usableQuality;
    } else if (rangeSpecificity === specificity) {
      selectedQuality = Math.max(selectedQuality, usableQuality);
    }
  }
  return selectedQuality > 0;
}

/** Adds a cache variance field without duplicating existing case-insensitive names. */
function mergeVary(existingVary, headerName) {
  const values = (existingVary || "")
    .split(",")
    .map((value) => value.trim())
    .filter(Boolean);

  if (!values.includes("*") && !values.some((value) => value.toLowerCase() === headerName.toLowerCase())) {
    values.push(headerName);
  }

  return values.join(", ");
}

/** Preserves origin headers while declaring both representation and encoding variance. */
function withVary(response) {
  const headers = new Headers(response.headers);
  const vary = mergeVary(headers.get("Vary"), "Accept");
  headers.set("Vary", mergeVary(vary, "Accept-Encoding"));

  return new Response(response.body, {
    status: response.status,
    statusText: response.statusText,
    headers
  });
}

/** Constructs the Worker's UTF-8 Markdown representation, including cache headers. */
function markdownResponse(body, status = 200) {
  return new Response(body, {
    status,
    headers: {
      "Content-Type": "text/markdown; charset=utf-8",
      "Cache-Control": "public, max-age=600",
      "Vary": "Accept, Accept-Encoding"
    }
  });
}

/** Loads the homepage Markdown source while preserving HEAD and error-response semantics. */
async function markdownHomepage(request, url) {
  const markdownUrl = new URL("/llms.txt", url);
  // Fetch the complete source without the client's range or representation validators.
  const markdown = await fetch(new Request(markdownUrl, { method: "GET" }));

  if (markdown.status === 200) {
    return markdownResponse(request.method === "HEAD" ? null : markdown.body);
  }

  return withVary(request.method === "HEAD" ? new Response(null, markdown) : markdown);
}

/** Routes redirects and negotiated Markdown requests, otherwise preserving the Pages origin. */
async function handleRequest(request) {
  const url = new URL(request.url);
  // Accept a single trailing slash on known shortcuts without matching child paths.
  const socialPath = url.pathname.endsWith("/") ? url.pathname.slice(0, -1) : url.pathname;
  // A shortcut subdomain always points to its fixed destination, regardless of path/query.
  const redirectTarget = SOCIAL_HOST_REDIRECTS.get(url.hostname)
    || SOCIAL_REDIRECTS.get(socialPath) || SITE_REDIRECTS.get(url.pathname);

  if (redirectTarget) {
    return Response.redirect(redirectTarget, 301);
  }

  const wantsMarkdown = acceptsMarkdown(request.headers.get("Accept"));
  const isHomepage = url.pathname === "/" || url.pathname === "/index.html";

  if (isHomepage && wantsMarkdown && (request.method === "GET" || request.method === "HEAD")) {
    return markdownHomepage(request, url);
  }

  const originResponse = await fetch(request);

  if (originResponse.status === 404 && wantsMarkdown) {
    return markdownResponse(request.method === "HEAD" ? null : MARKDOWN_NOT_FOUND, 404);
  }

  if (isHomepage || originResponse.status === 404) {
    return withVary(originResponse);
  }

  return originResponse;
}

export { acceptsMarkdown, handleRequest, mergeVary };

export default {
  fetch: handleRequest
};
