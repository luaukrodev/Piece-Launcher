use worker::{Method, Url};

const MAX_SEARCH_OFFSET: u32 = 10_000;
const MAX_PAGE_SIZE: u32 = 50;
const ALLOWED_LOADERS: [&str; 4] = ["1", "4", "5", "6"];
const ALLOWED_SORT_FIELDS: [&str; 4] = ["2", "3", "6", "11"];

#[derive(Debug, PartialEq, Eq)]
pub(crate) struct ProxyRoute {
    pub upstream_path: String,
    pub query: Vec<(String, String)>,
    pub cache_ttl: u32,
}

impl ProxyRoute {
    pub(crate) fn query_string(&self) -> String {
        url::form_urlencoded::Serializer::new(String::new())
            .extend_pairs(
                self.query
                    .iter()
                    .map(|(key, value)| (key.as_str(), value.as_str())),
            )
            .finish()
    }
}

pub(crate) enum Route {
    Health,
    PackFiles,
    Proxy(ProxyRoute),
}

#[derive(Debug)]
pub(crate) struct RouteError {
    pub status: u16,
    pub message: &'static str,
}

pub(crate) fn resolve(method: Method, path: &str, url: &Url) -> Result<Route, RouteError> {
    if path == "/health" && method == Method::Get {
        return Ok(Route::Health);
    }
    if path == "/v1/modpacks/curseforge/files" && method == Method::Post {
        return Ok(Route::PackFiles);
    }
    if method != Method::Get {
        return Err(RouteError {
            status: 405,
            message: "The request method is not supported for this route.",
        });
    }

    if path == "/v1/mods/search" {
        return search_route(url);
    }

    let path_suffix = match path.strip_prefix("/v1/mods/") {
        Some(path_suffix) => path_suffix,
        None => return Err(not_found()),
    };

    if let Some(project_id) = path_suffix.strip_suffix("/files") {
        if !is_project_id(project_id) {
            return Err(not_found());
        }
        return files_route(url, project_id);
    }

    if is_project_id(path_suffix) {
        return Ok(Route::Proxy(ProxyRoute {
            upstream_path: format!("/v1/mods/{path_suffix}"),
            query: Vec::new(),
            cache_ttl: 300,
        }));
    }

    Err(not_found())
}

fn search_route(url: &Url) -> Result<Route, RouteError> {
    let game_id = parameter(url, "gameId");
    let class_id = parameter(url, "classId");
    let index = integer_parameter(url, "index", 0);
    let page_size = integer_parameter(url, "pageSize", 20);
    let sort_field = parameter(url, "sortField").unwrap_or_else(|| "2".to_owned());
    let sort_order = parameter(url, "sortOrder").unwrap_or_else(|| "desc".to_owned());
    let search_filter = parameter(url, "searchFilter").unwrap_or_default();
    let game_version = parameter(url, "gameVersion");
    let loader = parameter(url, "modLoaderType");

    let (index, page_size) = match (index, page_size) {
        (Some(index), Some(page_size)) => (index, page_size),
        _ => return Err(invalid_search()),
    };
    let max_page_offset = index.checked_add(page_size);
    if game_id.as_deref() != Some("432")
        || class_id.as_deref() != Some("6")
        || index >= MAX_SEARCH_OFFSET
        || page_size == 0
        || page_size > MAX_PAGE_SIZE
        || max_page_offset.is_none_or(|offset| offset > MAX_SEARCH_OFFSET)
        || !ALLOWED_SORT_FIELDS.contains(&sort_field.as_str())
        || sort_order != "desc"
        || search_filter.encode_utf16().count() > 100
        || !is_valid_game_version(game_version.as_deref())
        || !is_valid_loader(loader.as_deref())
        || (loader.is_some() && game_version.is_none())
    {
        return Err(invalid_search());
    }

    let mut query = vec![
        ("gameId".to_owned(), "432".to_owned()),
        ("classId".to_owned(), "6".to_owned()),
        ("index".to_owned(), index.to_string()),
        ("pageSize".to_owned(), page_size.to_string()),
        ("sortField".to_owned(), sort_field),
        ("sortOrder".to_owned(), sort_order),
    ];
    if !search_filter.is_empty() {
        query.push(("searchFilter".to_owned(), search_filter));
    }
    if let Some(game_version) = game_version {
        query.push(("gameVersion".to_owned(), game_version));
    }
    if let Some(loader) = loader {
        query.push(("modLoaderType".to_owned(), loader));
    }

    Ok(Route::Proxy(ProxyRoute {
        upstream_path: "/v1/mods/search".to_owned(),
        query,
        cache_ttl: 60,
    }))
}

fn files_route(url: &Url, project_id: &str) -> Result<Route, RouteError> {
    let index = integer_parameter(url, "index", 0);
    let page_size = integer_parameter(url, "pageSize", 50);
    let game_version = parameter(url, "gameVersion");
    let loader = parameter(url, "modLoaderType");
    let (index, page_size) = match (index, page_size) {
        (Some(index), Some(page_size)) => (index, page_size),
        _ => return Err(invalid_files()),
    };

    let end_offset = index.checked_add(page_size);
    if index >= MAX_SEARCH_OFFSET
        || page_size == 0
        || page_size > MAX_PAGE_SIZE
        || end_offset.is_none_or(|offset| offset > MAX_SEARCH_OFFSET)
        || !is_valid_game_version(game_version.as_deref())
        || !is_valid_loader(loader.as_deref())
    {
        return Err(invalid_files());
    }

    let mut query = vec![
        ("index".to_owned(), index.to_string()),
        ("pageSize".to_owned(), page_size.to_string()),
    ];
    if let Some(game_version) = game_version {
        query.push(("gameVersion".to_owned(), game_version));
    }
    if let Some(loader) = loader {
        query.push(("modLoaderType".to_owned(), loader));
    }

    Ok(Route::Proxy(ProxyRoute {
        upstream_path: format!("/v1/mods/{project_id}/files"),
        query,
        cache_ttl: 60,
    }))
}

fn parameter(url: &Url, name: &str) -> Option<String> {
    url.query_pairs()
        .find(|(key, _)| key == name)
        .map(|(_, value)| value.into_owned())
}

fn integer_parameter(url: &Url, name: &str, default: u32) -> Option<u32> {
    let value = match parameter(url, name) {
        Some(value) => value,
        None => return Some(default),
    };
    if value.is_empty() || !value.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    value.parse().ok()
}

fn is_valid_game_version(value: Option<&str>) -> bool {
    value.is_none_or(|value| !value.is_empty() && value.encode_utf16().count() <= 32)
}

fn is_valid_loader(value: Option<&str>) -> bool {
    value.is_none_or(|value| ALLOWED_LOADERS.contains(&value))
}

fn is_project_id(value: &str) -> bool {
    !value.is_empty()
        && value.len() <= 10
        && value.as_bytes()[0] != b'0'
        && value.bytes().all(|byte| byte.is_ascii_digit())
}

fn invalid_search() -> RouteError {
    RouteError {
        status: 400,
        message: "Invalid Minecraft mod search parameters.",
    }
}

fn invalid_files() -> RouteError {
    RouteError {
        status: 400,
        message: "Invalid CurseForge file query parameters.",
    }
}

fn not_found() -> RouteError {
    RouteError {
        status: 404,
        message: "CurseForge proxy route not found.",
    }
}

#[cfg(test)]
mod tests {
    use super::{resolve, Route};
    use worker::{Method, Url};

    fn route(uri: &str) -> Result<Route, super::RouteError> {
        let url = Url::parse(uri).expect("test URL should parse");
        resolve(Method::Get, url.path(), &url)
    }

    #[test]
    fn health_is_available_without_api_query_parameters() {
        let url = Url::parse("https://worker/health").expect("test URL should parse");
        assert!(matches!(
            resolve(Method::Get, url.path(), &url),
            Ok(Route::Health)
        ));
    }

    #[test]
    fn search_rejects_other_games_and_classes() {
        assert_eq!(
            route("https://worker/v1/mods/search?gameId=1&classId=6")
                .err()
                .map(|error| error.status),
            Some(400)
        );
    }

    #[test]
    fn search_uses_validated_defaults_and_canonical_query_order() {
        let Route::Proxy(route) =
            route("https://worker/v1/mods/search?gameId=432&classId=6&searchFilter=fast+mods")
                .expect("valid search should be accepted")
        else {
            panic!("expected proxy route");
        };
        assert_eq!(
			route.query_string(),
			"gameId=432&classId=6&index=0&pageSize=20&sortField=2&sortOrder=desc&searchFilter=fast+mods"
		);
        assert_eq!(route.cache_ttl, 60);
    }

    #[test]
    fn search_rejects_loader_without_game_version_and_overlarge_pages() {
        assert_eq!(
            route("https://worker/v1/mods/search?gameId=432&classId=6&modLoaderType=4")
                .err()
                .map(|error| error.status),
            Some(400)
        );
        assert_eq!(
            route("https://worker/v1/mods/search?gameId=432&classId=6&pageSize=51")
                .err()
                .map(|error| error.status),
            Some(400)
        );
    }

    #[test]
    fn project_and_file_routes_only_accept_positive_decimal_ids() {
        assert!(matches!(
            route("https://worker/v1/mods/123"),
            Ok(Route::Proxy(_))
        ));
        assert_eq!(
            route("https://worker/v1/mods/01")
                .err()
                .map(|error| error.status),
            Some(404)
        );
        assert!(matches!(
            route("https://worker/v1/mods/123/files"),
            Ok(Route::Proxy(_))
        ));
    }

    #[test]
    fn non_get_requests_are_rejected_except_the_pack_resolution_route() {
        let url = Url::parse("https://worker/v1/mods/search?gameId=432&classId=6")
            .expect("test URL should parse");
        assert_eq!(
            resolve(Method::Post, url.path(), &url)
                .err()
                .map(|error| error.status),
            Some(405)
        );
        let pack_url = Url::parse("https://worker/v1/modpacks/curseforge/files")
            .expect("test URL should parse");
        assert!(matches!(
            resolve(Method::Post, pack_url.path(), &pack_url),
            Ok(Route::PackFiles)
        ));
    }
}
