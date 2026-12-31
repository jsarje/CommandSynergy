window.commandSynergyAccountAuth = {
    async request(method, path, body) {
        const headers = { Accept: "application/json" };
        const options = {
            method,
            credentials: "same-origin",
            cache: "no-store",
            headers
        };

        if (body !== null) {
            headers["Content-Type"] = "application/json";
            options.body = body;
        }

        const response = await fetch(path, options);
        return {
            statusCode: response.status,
            body: await response.text()
        };
    }
};
