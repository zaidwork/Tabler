// ROMA Club - Real Web Push Delivery Edge Function (VAPID, 50-item batching, auto-cleanup)
// Secrets required in Supabase Project Secrets:
//   VAPID_PUBLIC_KEY, VAPID_PRIVATE_KEY, VAPID_SUBJECT, SUPABASE_URL, SUPABASE_SERVICE_ROLE_KEY

import { createClient } from "https://esm.sh/@supabase/supabase-js@2.49.1";
import webpush from "npm:web-push@3.6.7";

const CORS_HEADERS: Record<string, string> = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, x-client-info, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

interface PushRequestBody {
  customer_id?: number | null;
  customer_ids?: number[] | null;
  title?: string;
  body?: string;
  url?: string;
  tag?: string;
}

Deno.serve(async (req: Request) => {
  if (req.method === "OPTIONS") {
    return new Response("ok", { headers: CORS_HEADERS });
  }

  if (req.method !== "POST") {
    return new Response(JSON.stringify({ ok: false, error: "METHOD_NOT_ALLOWED" }), {
      status: 405,
      headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
    });
  }

  try {
    const supabaseUrl = Deno.env.get("SUPABASE_URL") ?? "";
    const serviceKey = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY") ?? "";
    const vapidPublic = Deno.env.get("VAPID_PUBLIC_KEY") ?? "";
    const vapidPrivate = Deno.env.get("VAPID_PRIVATE_KEY") ?? "";
    const vapidSubject = Deno.env.get("VAPID_SUBJECT") ?? "mailto:zaidbashardaraghmeh@gmail.com";

    if (!supabaseUrl || !serviceKey || !vapidPublic || !vapidPrivate) {
      return new Response(JSON.stringify({ ok: false, error: "MISSING_VAPID_CONFIG" }), {
        status: 500,
        headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
      });
    }

    webpush.setVapidDetails(vapidSubject, vapidPublic, vapidPrivate);

    const payload: PushRequestBody = await req.json();
    const title = (payload.title ?? "ROMA Cafe ☕").trim().slice(0, 120);
    const body = (payload.body ?? "").trim().slice(0, 500);
    const url = (payload.url ?? "/").trim();
    const tag = (payload.tag ?? "roma-club").trim().slice(0, 48);

    if (!body) {
      return new Response(JSON.stringify({ ok: false, error: "EMPTY_BODY" }), {
        status: 400,
        headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
      });
    }

    const admin = createClient(supabaseUrl, serviceKey, {
      auth: { persistSession: false, autoRefreshToken: false },
    });

    let query = admin
      .from("roma_push_subscriptions")
      .select("id, customer_id, endpoint, p256dh, auth");

    if (Array.isArray(payload.customer_ids) && payload.customer_ids.length > 0) {
      query = query.in("customer_id", payload.customer_ids);
    } else if (typeof payload.customer_id === "number" && payload.customer_id > 0) {
      query = query.eq("customer_id", payload.customer_id);
    }

    const { data: subs, error: fetchError } = await query;
    if (fetchError) {
      return new Response(JSON.stringify({ ok: false, error: fetchError.message }), {
        status: 500,
        headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
      });
    }

    if (!subs || subs.length === 0) {
      return new Response(JSON.stringify({ ok: true, sent: 0, failed: 0, cleaned: 0 }), {
        status: 200,
        headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
      });
    }

    const notificationJson = JSON.stringify({
      title,
      body,
      url,
      tag,
      icon: "/icon.png",
      badge: "/icon.png",
      timestamp: Date.now(),
    });

    let sent = 0;
    let failed = 0;
    const staleIds: number[] = [];
    const batchSize = 50;

    for (let i = 0; i < subs.length; i += batchSize) {
      const batch = subs.slice(i, i + batchSize);
      await Promise.all(
        batch.map(async (sub) => {
          try {
            await webpush.sendNotification(
              {
                endpoint: sub.endpoint,
                keys: { p256dh: sub.p256dh, auth: sub.auth },
              },
              notificationJson,
              { TTL: 86400 }
            );
            sent++;
          } catch (err: unknown) {
            failed++;
            const statusCode = (err as { statusCode?: number })?.statusCode;
            if (statusCode === 404 || statusCode === 410) {
              staleIds.push(sub.id);
            }
          }
        })
      );
    }

    if (staleIds.length > 0) {
      await admin.from("roma_push_subscriptions").delete().in("id", staleIds);
    }

    return new Response(
      JSON.stringify({ ok: true, total: subs.length, sent, failed, cleaned: staleIds.length }),
      {
        status: 200,
        headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
      }
    );
  } catch (err: unknown) {
    const msg = err instanceof Error ? err.message : String(err);
    return new Response(JSON.stringify({ ok: false, error: msg }), {
      status: 500,
      headers: { ...CORS_HEADERS, "Content-Type": "application/json" },
    });
  }
});
