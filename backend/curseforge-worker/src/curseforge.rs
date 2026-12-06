use futures_util::{future, StreamExt};
use serde::{de::DeserializeOwned, Deserialize, Serialize};
use std::collections::HashSet;
use wasm_bindgen::JsValue;
use worker::{
    console_error, Cache, Context, Fetch, Headers, Method, Request, RequestInit, Response,
    ResponseBuilder, Url,
};

use crate::{error_response, routes::ProxyRoute};

const API_ORIGIN: &str = "https://api.curseforge.com";
const MAX_PACK_BODY_BYTES: usize = 32_000;
const MAX_SAFE_INTEGER: u64 = 9_007_199_254_740_991;

pub(crate) async fn proxy(
    request_url: &Url,
    route: &ProxyRoute,
    api_key: &str,
    ctx: &Context,
) -> worker::Result<Response> {
    let query = route.query_string();
    let mut cache_url = request_url.clone();
    cache_url.set_query(if query.is_empty() {
        None
    } else {
        Some(query.as_str())
    });
    let cache_key = cache_url.to_string();
    let cache = Cache::default();

    match cache.get(cache_key.as_str(), false).await {
        Ok(Some(response)) => return Ok(response),
        Ok(None) => {}
        Err(error) => console_error!("CurseForge cache read failed: {:?}", error),
    }

    let upstream_url = if query.is_empty() {
        format!("{API_ORIGIN}{}", route.upstream_path)
    } else {
        format!("{API_ORIGIN}{}?{query}", route.upstream_path)
    };
    let mut upstream = match fetch_upstream(&upstream_url, api_key, Method::Get, None).await {
        Ok(response) => response,
        Err(UpstreamError::Network) => {
            return error_response(502, "The CurseForge API could not be reached.");
        }
        Err(UpstreamError::HttpStatus(status)) => {
            console_error!("CurseForge API returned HTTP {status}.");
            return error_response(502, format!("The CurseForge API returned HTTP {status}."));
        }
        Err(UpstreamError::InvalidJson) => {
            return error_response(502, "The CurseForge API returned an invalid response.");
        }
    };

    let status = upstream.status_code();
    let content_type = match upstream.headers().get("Content-Type") {
        Ok(Some(content_type)) => content_type,
        Ok(None) => "application/json".to_owned(),
        Err(error) => {
            console_error!(
                "Could not read CurseForge response content type: {:?}",
                error
            );
            "application/json".to_owned()
        }
    };
    let cached_body = match upstream.cloned() {
        Ok(cached_response) => Some(cached_response.body().clone()),
        Err(error) => {
            console_error!(
                "Could not clone CurseForge response for caching: {:?}",
                error
            );
            None
        }
    };

    let response_headers = Headers::new();
    response_headers.set("Content-Type", &content_type)?;
    response_headers.set(
        "Cache-Control",
        &format!("public, max-age={}", route.cache_ttl),
    )?;
    let response = ResponseBuilder::new()
        .with_status(status)
        .with_headers(response_headers)
        .body(upstream.body().clone());

    if let Some(cached_body) = cached_body {
        let cache_headers = Headers::new();
        cache_headers.set("Content-Type", &content_type)?;
        cache_headers.set(
            "Cache-Control",
            &format!("public, max-age={}", route.cache_ttl),
        )?;
        let cache_response = ResponseBuilder::new()
            .with_status(status)
            .with_headers(cache_headers)
            .body(cached_body);
        let cache_key = cache_key.clone();
        ctx.wait_until(async move {
            if let Err(error) = cache.put(cache_key.as_str(), cache_response).await {
                console_error!("CurseForge cache write failed: {:?}", error);
            }
        });
    }

    Ok(response)
}

pub(crate) async fn resolve_pack_files(
    request: &mut Request,
    api_key: &str,
) -> worker::Result<Response> {
    let references = match read_pack_file_references(request).await {
        Ok(references) => references,
        Err(error) => return error_response(error.status, error.message),
    };

    let project_ids = references
        .iter()
        .map(|file| file.project_id)
        .collect::<HashSet<_>>();
    let file_ids = references
        .iter()
        .map(|file| file.file_id)
        .collect::<HashSet<_>>();
    let project_body = match serde_json::to_string(&serde_json::json!({ "modIds": project_ids })) {
        Ok(body) => body,
        Err(error) => {
            console_error!("Could not serialize CurseForge project lookup: {:?}", error);
            return error_response(500, "The modpack file request could not be processed.");
        }
    };
    let file_body = match serde_json::to_string(&serde_json::json!({ "fileIds": file_ids })) {
        Ok(body) => body,
        Err(error) => {
            console_error!("Could not serialize CurseForge file lookup: {:?}", error);
            return error_response(500, "The modpack file request could not be processed.");
        }
    };

    let (projects, files) = future::join(
        fetch_json::<ProjectBatchResponse>(
            &format!("{API_ORIGIN}/v1/mods"),
            api_key,
            Method::Post,
            Some(&project_body),
        ),
        fetch_json::<FileBatchResponse>(
            &format!("{API_ORIGIN}/v1/mods/files"),
            api_key,
            Method::Post,
            Some(&file_body),
        ),
    )
    .await;

    let projects = match projects {
        Ok(projects) => projects,
        Err(error) => return pack_upstream_error(error),
    };
    let files = match files {
        Ok(files) => files,
        Err(error) => return pack_upstream_error(error),
    };

    let data = filter_resolved_files(
        &references,
        projects.data.unwrap_or_default(),
        files.data.unwrap_or_default(),
    );

    let headers = Headers::new();
    headers.set("Cache-Control", "no-store")?;
    Ok(Response::from_json(&PackFilesResponse { data })?.with_headers(headers))
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct PackFileReference {
    project_id: u64,
    file_id: u64,
}

#[derive(Deserialize)]
struct PackFileRequest {
    files: Vec<PackFileReference>,
}

#[derive(Debug)]
struct PackInputError {
    status: u16,
    message: &'static str,
}

async fn read_pack_file_references(
    request: &mut Request,
) -> Result<Vec<PackFileReference>, PackInputError> {
    let declared_length = request
        .headers()
        .get("Content-Length")
        .ok()
        .flatten()
        .and_then(|length| length.parse::<usize>().ok())
        .unwrap_or(0);
    if declared_length > MAX_PACK_BODY_BYTES {
        return Err(PackInputError {
            status: 413,
            message: "The modpack file request is too large.",
        });
    }

    let mut stream = request.stream().map_err(|_| PackInputError {
        status: 400,
        message: "A valid JSON request body is required.",
    })?;
    let mut body = Vec::with_capacity(MAX_PACK_BODY_BYTES.min(declared_length));
    while let Some(chunk) = stream.next().await {
        let chunk = chunk.map_err(|_| PackInputError {
            status: 400,
            message: "A valid JSON request body is required.",
        })?;
        if body.len().saturating_add(chunk.len()) > MAX_PACK_BODY_BYTES {
            return Err(PackInputError {
                status: 413,
                message: "The modpack file request is too large.",
            });
        }
        body.extend_from_slice(&chunk);
    }

    parse_pack_file_request(&body)
}

fn parse_pack_file_request(body: &[u8]) -> Result<Vec<PackFileReference>, PackInputError> {
    let request: PackFileRequest = serde_json::from_slice(body).map_err(|_| PackInputError {
        status: 400,
        message: "A valid JSON request body is required.",
    })?;
    if request.files.is_empty() || request.files.len() > 100 {
        return Err(PackInputError {
            status: 400,
            message: "Provide between 1 and 100 CurseForge file references.",
        });
    }
    if request.files.iter().any(|file| {
        file.project_id == 0
            || file.file_id == 0
            || file.project_id > MAX_SAFE_INTEGER
            || file.file_id > MAX_SAFE_INTEGER
    }) {
        return Err(PackInputError {
            status: 400,
            message: "Each file reference must include positive projectId and fileId values.",
        });
    }
    Ok(request.files)
}

fn filter_resolved_files(
    references: &[PackFileReference],
    projects: Vec<CurseForgeProject>,
    files: Vec<CurseForgeFile>,
) -> Vec<ResolvedPackFile> {
    let allowed_projects = projects
        .into_iter()
        .filter(|project| {
            project.game_id == 432 && project.class_id == 6 && project.allow_mod_distribution
        })
        .map(|project| project.id)
        .collect::<HashSet<_>>();
    let requested_pairs = references
        .iter()
        .map(|file| (file.project_id, file.file_id))
        .collect::<HashSet<_>>();

    files
        .into_iter()
        .filter_map(|file| {
            let download_url = file.download_url?;
            if !download_url.starts_with("https://")
                || !allowed_projects.contains(&file.mod_id)
                || !requested_pairs.contains(&(file.mod_id, file.id))
            {
                return None;
            }
            Some(ResolvedPackFile {
                project_id: file.mod_id,
                file_id: file.id,
                file_name: file.file_name,
                download_url,
                file_length: file.file_length,
                hashes: file
                    .hashes
                    .into_iter()
                    .filter(|hash| hash.algo == 1)
                    .collect(),
            })
        })
        .collect()
}

async fn fetch_upstream(
    url: &str,
    api_key: &str,
    method: Method,
    body: Option<&str>,
) -> Result<Response, UpstreamError> {
    let headers = Headers::new();
    headers
        .set("Accept", "application/json")
        .map_err(|_| UpstreamError::Network)?;
    headers
        .set("x-api-key", api_key)
        .map_err(|_| UpstreamError::Network)?;
    if body.is_some() {
        headers
            .set("Content-Type", "application/json")
            .map_err(|_| UpstreamError::Network)?;
    }

    let mut init = RequestInit::new();
    init.with_method(method).with_headers(headers);
    if let Some(body) = body {
        init.with_body(Some(JsValue::from_str(body)));
    }
    let request = Request::new_with_init(url, &init).map_err(|_| UpstreamError::Network)?;
    let response = Fetch::Request(request)
        .send()
        .await
        .map_err(|_| UpstreamError::Network)?;
    let status = response.status_code();
    if !(200..300).contains(&status) {
        return Err(UpstreamError::HttpStatus(status));
    }
    Ok(response)
}

async fn fetch_json<T: DeserializeOwned>(
    url: &str,
    api_key: &str,
    method: Method,
    body: Option<&str>,
) -> Result<T, UpstreamError> {
    let mut response = fetch_upstream(url, api_key, method, body).await?;
    response
        .json::<T>()
        .await
        .map_err(|_| UpstreamError::InvalidJson)
}

fn pack_upstream_error(error: UpstreamError) -> worker::Result<Response> {
    match error {
        UpstreamError::Network => error_response(502, "The CurseForge API could not be reached."),
        UpstreamError::HttpStatus(status) => {
            console_error!("CurseForge modpack lookup returned HTTP {status}.");
            error_response(
                502,
                "The CurseForge API could not resolve the modpack files.",
            )
        }
        UpstreamError::InvalidJson => error_response(
            502,
            "The CurseForge API returned an invalid modpack file response.",
        ),
    }
}

enum UpstreamError {
    Network,
    HttpStatus(u16),
    InvalidJson,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct ProjectBatchResponse {
    data: Option<Vec<CurseForgeProject>>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct CurseForgeProject {
    id: u64,
    game_id: u64,
    class_id: u64,
    allow_mod_distribution: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct FileBatchResponse {
    data: Option<Vec<CurseForgeFile>>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct CurseForgeFile {
    id: u64,
    mod_id: u64,
    #[serde(default)]
    file_name: String,
    download_url: Option<String>,
    #[serde(default)]
    file_length: u64,
    #[serde(default)]
    hashes: Vec<CurseForgeHash>,
}

#[derive(Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
struct CurseForgeHash {
    algo: u64,
    value: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PackFilesResponse {
    data: Vec<ResolvedPackFile>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct ResolvedPackFile {
    project_id: u64,
    file_id: u64,
    file_name: String,
    download_url: String,
    file_length: u64,
    hashes: Vec<CurseForgeHash>,
}

#[cfg(test)]
mod tests {
    use super::{
        filter_resolved_files, parse_pack_file_request, CurseForgeFile, CurseForgeHash,
        CurseForgeProject, PackFileReference, MAX_SAFE_INTEGER,
    };

    #[test]
    fn pack_file_request_limits_reference_count() {
        assert_eq!(
            parse_pack_file_request(br#"{"files":[]}"#)
                .expect_err("empty references must be rejected")
                .status,
            400
        );
        assert_eq!(
            parse_pack_file_request(br#"{"files":[{"projectId":1,"fileId":2}]}"#)
                .expect("one reference should be accepted")
                .len(),
            1
        );
        let files = vec![serde_json::json!({"projectId": 1, "fileId": 2}); 101];
        let body = serde_json::to_vec(&serde_json::json!({ "files": files }))
            .expect("test request should serialize");
        assert_eq!(
            parse_pack_file_request(&body)
                .expect_err("more than one hundred references must be rejected")
                .status,
            400
        );
    }

    #[test]
    fn pack_file_reference_ids_are_unsigned_integers() {
        for body in [
            br#"{"files":[{"projectId":-1,"fileId":2}]}"#.as_slice(),
            br#"{"files":[{"projectId":0,"fileId":2}]}"#.as_slice(),
            br#"{"files":[{"projectId":1.5,"fileId":2}]}"#.as_slice(),
        ] {
            assert_eq!(
                parse_pack_file_request(body)
                    .expect_err("invalid IDs must be rejected")
                    .status,
                400
            );
        }
        let body = format!(
            r#"{{"files":[{{"projectId":{},"fileId":2}}]}}"#,
            MAX_SAFE_INTEGER + 1
        );
        assert_eq!(
            parse_pack_file_request(body.as_bytes())
                .expect_err("IDs above the JavaScript safe integer range must be rejected")
                .status,
            400
        );
    }

    #[test]
    fn pack_resolution_only_returns_requested_secure_distributable_files() {
        let references = vec![
            PackFileReference {
                project_id: 12,
                file_id: 34,
            },
            PackFileReference {
                project_id: 13,
                file_id: 35,
            },
        ];
        let projects = vec![
            CurseForgeProject {
                id: 12,
                game_id: 432,
                class_id: 6,
                allow_mod_distribution: true,
            },
            CurseForgeProject {
                id: 13,
                game_id: 432,
                class_id: 6,
                allow_mod_distribution: false,
            },
            CurseForgeProject {
                id: 14,
                game_id: 1,
                class_id: 6,
                allow_mod_distribution: true,
            },
        ];
        let files = vec![
            CurseForgeFile {
                id: 34,
                mod_id: 12,
                file_name: "allowed.jar".to_owned(),
                download_url: Some("https://files.example/allowed.jar".to_owned()),
                file_length: 123,
                hashes: vec![
                    CurseForgeHash {
                        algo: 1,
                        value: "sha1".to_owned(),
                    },
                    CurseForgeHash {
                        algo: 2,
                        value: "other".to_owned(),
                    },
                ],
            },
            CurseForgeFile {
                id: 35,
                mod_id: 13,
                file_name: "restricted.jar".to_owned(),
                download_url: Some("https://files.example/restricted.jar".to_owned()),
                file_length: 456,
                hashes: Vec::new(),
            },
            CurseForgeFile {
                id: 36,
                mod_id: 12,
                file_name: "unrequested.jar".to_owned(),
                download_url: Some("https://files.example/unrequested.jar".to_owned()),
                file_length: 789,
                hashes: Vec::new(),
            },
            CurseForgeFile {
                id: 37,
                mod_id: 12,
                file_name: "insecure.jar".to_owned(),
                download_url: Some("http://files.example/insecure.jar".to_owned()),
                file_length: 12,
                hashes: Vec::new(),
            },
        ];

        let resolved = filter_resolved_files(&references, projects, files);
        assert_eq!(resolved.len(), 1);
        assert_eq!(resolved[0].file_id, 34);
        assert_eq!(resolved[0].hashes.len(), 1);
        assert_eq!(resolved[0].hashes[0].value, "sha1");
    }
}
