{{- define "cloudcrate.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "cloudcrate.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- $name := default .Chart.Name .Values.nameOverride -}}
{{- if contains $name .Release.Name -}}
{{- .Release.Name | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{- define "cloudcrate.chart" -}}
{{- printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "cloudcrate.commonLabels" -}}
helm.sh/chart: {{ include "cloudcrate.chart" . }}
app.kubernetes.io/name: {{ include "cloudcrate.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
app.kubernetes.io/version: {{ .Chart.AppVersion | quote }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
{{- with .Values.commonLabels }}
{{ toYaml . }}
{{- end }}
{{- end -}}

{{- define "cloudcrate.selectorLabels" -}}
app.kubernetes.io/name: {{ include "cloudcrate.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "cloudcrate.secretName" -}}
{{- default (printf "%s-secrets" (include "cloudcrate.fullname" .)) .Values.secrets.existingSecret -}}
{{- end -}}

{{- define "cloudcrate.configMapName" -}}
{{- printf "%s-config" (include "cloudcrate.fullname" .) -}}
{{- end -}}

{{- define "cloudcrate.apiServiceAccountName" -}}
{{- if .Values.rbac.create -}}
{{- printf "%s-api" (include "cloudcrate.fullname" .) -}}
{{- else -}}
{{- required "rbac.apiServiceAccountName is required when rbac.create=false" .Values.rbac.apiServiceAccountName -}}
{{- end -}}
{{- end -}}

{{- define "cloudcrate.workerServiceAccountName" -}}
{{- if .Values.rbac.create -}}
{{- printf "%s-worker" (include "cloudcrate.fullname" .) -}}
{{- else -}}
{{- required "rbac.workerServiceAccountName is required when rbac.create=false" .Values.rbac.workerServiceAccountName -}}
{{- end -}}
{{- end -}}

{{- define "cloudcrate.dataProtectionClaimName" -}}
{{- printf "%s-api-dataprotection" (include "cloudcrate.fullname" .) -}}
{{- end -}}

{{- define "cloudcrate.postgresConnectionString" -}}
{{- if .Values.secrets.connectionString -}}
{{- .Values.secrets.connectionString -}}
{{- else if .Values.postgres.enabled -}}
{{- printf "Host=postgres;Port=5432;Database=%s;Username=%s;Password=%s" .Values.postgres.auth.database .Values.postgres.auth.username .Values.secrets.databasePassword -}}
{{- else -}}
{{- fail "secrets.connectionString is required when postgres.enabled=false and secrets.existingSecret is not set" -}}
{{- end -}}
{{- end -}}
