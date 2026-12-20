import type { DashboardData, SectionData, SectionSpec } from "./types";

export async function fetchDashboard(url: string, projectId: number | null, signal?: AbortSignal): Promise<DashboardData> {
  const query = projectId ? `${url}${url.includes("?") ? "&" : "?"}projectId=${projectId}` : url;
  const res = await fetch(query, { credentials: "same-origin", headers: { Accept: "application/json" }, signal });
  if (!res.ok) throw new Error(String(res.status));
  return (await res.json()) as DashboardData;
}

/** The rows of a data source of a definition (`/d/{source}`), asked with the project filter; null when the user may not read it (the answer is then not JSON). */
async function fetchSource(source: string, projectId: number | null, signal?: AbortSignal): Promise<{ items: Record<string, unknown>[] } | null> {
  const res = await fetch(`/d/${encodeURIComponent(source)}${projectId ? `?f.projectId=${projectId}` : ""}`, { credentials: "same-origin", headers: { Accept: "application/json" }, signal });
  if (res.status === 403 || res.status === 404) return null;
  if (!res.ok) throw new Error(String(res.status));
  if (!(res.headers.get("content-type") ?? "").includes("json")) return null;
  return (await res.json()) as { items: Record<string, unknown>[] };
}

/** Reads the sections a definition declares: each one is its numbers (one-row sources) and its series; a section the user may not read is left out, one that fails is named in `failed`. */
export async function fetchSections(specs: SectionSpec[], projectId: number | null, signal?: AbortSignal): Promise<{ sections: SectionData[]; failed: string[] }> {
  const failed: string[] = [];
  const read = await Promise.all(specs.map(async (spec): Promise<SectionData | null> => {
    try {
      const numbers: Record<string, number> = {};
      for (const total of spec.totals) {
        const answer = await fetchSource(total.source, projectId, signal);
        if (!answer) return null;
        const row = answer.items[0] ?? {};
        for (const [name, column] of Object.entries(total.fields)) numbers[name] = Number(row[column] ?? 0);
      }
      let items: SectionData["items"] = [];
      if (spec.series) {
        const answer = await fetchSource(spec.series.source, projectId, signal);
        if (!answer) return null;
        const { label, value } = spec.series;
        items = answer.items.map(r => ({ label: String(r[label] ?? ""), value: Number(r[value] ?? 0) }));
      }
      return { spec, numbers, items };
    } catch (e) {
      if ((e as Error).name === "AbortError") throw e;
      failed.push(spec.key);
      return null;
    }
  }));
  return { sections: read.filter((s): s is SectionData => s !== null), failed };
}
