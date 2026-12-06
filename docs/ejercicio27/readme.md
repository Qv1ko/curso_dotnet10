# Lanzamiento canario de Pagos 2.1.0

**Aplicar** (mismo namespace que `gw-plataforma`):
`kubectl apply -f pagos.yaml`

**Comprobar** que el Pod nuevo está listo (debe verse `1/1 Running`):
`kubectl rollout status deployment/pagos-v2` y `kubectl get pods -l app=pagos,version=v2`

**Revertir todo el tráfico a la estable, sin borrar nada** (pagos-v2 sigue desplegado con peso 0):
`kubectl patch httproute pagos --type=json -p '[{"op":"replace","path":"/spec/rules/0/backendRefs/0/weight","value":100},{"op":"replace","path":"/spec/rules/0/backendRefs/1/weight","value":0}]'`

**Decisión: Canary y no Blue-Green.** Blue-Green exige tener un entorno completo duplicado, es decir, 10 Pods nuevos
(2000m de CPU y 2560Mi de memoria), y el clúster solo tiene hueco para 3 Pods. El canario necesita únicamente 1 Pod
(200m y 256Mi), deja 2 Pods de margen para subir réplicas, y el reparto 95/5 se controla con pesos de la HTTPRoute
sin depender del número de Pods.
