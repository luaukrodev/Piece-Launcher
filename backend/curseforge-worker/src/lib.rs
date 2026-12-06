mod curseforge;
mod routes;

use serde::Serialize;
use worker::{console_error, Context, Env, Headers, Request, Response};
use worker_macros::event;

#[derive(Serialize)]
struct HealthResponse {
    status: &'static str,
}

#[derive(Serialize)]
struct ErrorResponse {
    error: String,
}

#[event(fetch)]
async fn main(mut request: Request, env: Env, ctx: Context) -> worker::Result<Response> {
    let url = request.url()?;
    let route = match routes::resolve(request.method(), url.path(), &url) {
        Ok(route) => route,
        Err(error) => return error_response(error.status, error.message),
    };

    match route {
        routes::Route::Health => Response::from_json(&HealthResponse { status: "ok" }),
        routes::Route::PackFiles => {
            let api_key = match get_api_key(&env) {
                Ok(api_key) => api_key,
                Err((status, message)) => return error_response(status, message),
            };
            if let Err((status, message)) = check_rate_limit(&request, &env).await {
                return error_response(status, message);
            }
            curseforge::resolve_pack_files(&mut request, &api_key).await
        }
        routes::Route::Proxy(proxy_route) => {
            let api_key = match get_api_key(&env) {
                Ok(api_key) => api_key,
                Err((status, message)) => return error_response(status, message),
            };
            if let Err((status, message)) = check_rate_limit(&request, &env).await {
                return error_response(status, message);
            }
            curseforge::proxy(&url, &proxy_route, &api_key, &ctx).await
        }
    }
}

fn get_api_key(env: &Env) -> Result<String, (u16, &'static str)> {
    let api_key = match env.secret("CURSEFORGE_API_KEY") {
        Ok(api_key) => api_key.to_string(),
        Err(error) => {
            console_error!("CurseForge API key binding is unavailable: {:?}", error);
            return Err((
                503,
                "The CurseForge API key is not configured on the Worker.",
            ));
        }
    };
    let api_key = api_key.trim().to_owned();
    if api_key.is_empty() {
        return Err((
            503,
            "The CurseForge API key is not configured on the Worker.",
        ));
    }
    Ok(api_key)
}

async fn check_rate_limit(request: &Request, env: &Env) -> Result<(), (u16, &'static str)> {
    let limiter = match env.rate_limiter("CURSEFORGE_API_RATE_LIMITER") {
        Ok(limiter) => limiter,
        Err(error) => {
            console_error!(
                "CurseForge rate limiter binding is unavailable: {:?}",
                error
            );
            return Err((503, "The request limiter is unavailable."));
        }
    };
    let client_ip = match request.headers().get("CF-Connecting-IP") {
        Ok(Some(client_ip)) => client_ip,
        Ok(None) => "unknown".to_owned(),
        Err(error) => {
            console_error!("Could not read the client IP header: {:?}", error);
            return Err((503, "The request limiter is unavailable."));
        }
    };
    match limiter.limit(client_ip).await {
        Ok(outcome) if outcome.success => Ok(()),
        Ok(_) => Err((429, "Too many requests. Try again shortly.")),
        Err(error) => {
            console_error!("CurseForge rate limit check failed: {:?}", error);
            Err((503, "The request limiter is unavailable."))
        }
    }
}

fn error_response(status: u16, message: impl Into<String>) -> worker::Result<Response> {
    let headers = Headers::new();
    headers.set("Cache-Control", "no-store")?;
    Ok(Response::from_json(&ErrorResponse {
        error: message.into(),
    })?
    .with_status(status)
    .with_headers(headers))
}
